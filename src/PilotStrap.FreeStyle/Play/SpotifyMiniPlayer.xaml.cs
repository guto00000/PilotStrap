using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PilotStrap.FreeStyle.Play;

public partial class SpotifyMiniPlayer : UserControl
{
    private readonly SpotifyNowPlaying _spotify = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly bool _installed = SpotifyNowPlaying.IsInstalled();
    private NowPlaying? _now;
    private string? _coverKey;
    private bool _reading;

    public SpotifyMiniPlayer()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await RefreshAsync();
        // Só consulta o Windows enquanto o player está na tela.
        Loaded += async (_, _) =>
        {
            if (!_installed)
                return;
            _timer.Start();
            await RefreshAsync();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async Task RefreshAsync()
    {
        if (_reading)
            return;
        _reading = true;
        try
        {
            _now = await _spotify.ReadAsync();
            Render();
            if (_now is not null && _now.TrackKey != _coverKey)
            {
                _coverKey = _now.TrackKey;
                ShowCover(await _spotify.ReadCoverAsync());
            }
        }
        finally
        {
            _reading = false;
        }
    }

    private void Render()
    {
        Visibility = _installed || _now is not null ? Visibility.Visible : Visibility.Collapsed;
        PlayingView.Visibility = _now is null ? Visibility.Collapsed : Visibility.Visible;
        ClosedView.Visibility = _now is null ? Visibility.Visible : Visibility.Collapsed;
        if (_now is null)
            return;

        var now = DateTimeOffset.Now;
        TitleText.Text = _now.Title.Length > 0 ? _now.Title : "Spotify";
        ArtistText.Text = _now.Artist;
        ToolTip = _now.Album.Length > 0 ? $"{TitleText.Text} — {_now.Artist}\n{_now.Album}" : $"{TitleText.Text} — {_now.Artist}";
        ClockText.Text = _now.Duration > TimeSpan.Zero
            ? $"{NowPlaying.Clock(_now.PositionNow(now))} / {NowPlaying.Clock(_now.Duration)}"
            : "";
        ProgressFill.Width = ProgressTrack.ActualWidth * _now.Progress(now);
        PlayPauseButton.Content = _now.IsPlaying ? "" : "";
        PlayPauseButton.ToolTip = _now.IsPlaying ? "Pausar" : "Tocar";
    }

    private void ShowCover(byte[]? bytes)
    {
        if (bytes is null)
        {
            CoverImage.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 92; // 46 px em telas 200%
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            CoverImage.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            CoverImage.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException)
        {
            CoverImage.Visibility = Visibility.Collapsed; // capa num formato que o WPF não lê: fica o ícone
        }
    }

    private async void OnPlayPause(object sender, RoutedEventArgs e) { await _spotify.PlayPauseAsync(); await RefreshAsync(); }
    private async void OnNext(object sender, RoutedEventArgs e) { await _spotify.NextAsync(); await RefreshAsync(); }
    private async void OnPrevious(object sender, RoutedEventArgs e) { await _spotify.PreviousAsync(); await RefreshAsync(); }

    private void OnOpenSpotify(object sender, RoutedEventArgs e)
    {
        if (e is MouseButtonEventArgs { ChangedButton: not MouseButton.Left })
            return;
        SpotifyNowPlaying.Open();
    }
}
