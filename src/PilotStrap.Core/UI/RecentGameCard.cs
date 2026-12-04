using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.UI;

/// <summary>ICommand simples para os botões dos cards.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;

    public RelayCommand(Action execute) => _execute = execute;

    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => _execute();
}

/// <summary>Item visual do "Continuar jogando" (usado pelo PilotRecentGameCardTemplate).</summary>
public sealed class RecentGameCard
{
    /// <param name="rejoin">Opcional: mostra o botão "Reentrar no último servidor" quando o jogo tem JobId válido.</param>
    public RecentGameCard(RecentGame game, Action<RecentGame> play, Action<RecentGame>? rejoin = null)
    {
        Game = game;
        Thumbnail = TryLoadImage(game.ThumbnailUrl) ?? TryLoadImage(game.IconUrl);
        PlayCommand = new RelayCommand(() => play(game));
        OpenPageCommand = new RelayCommand(() => OpenUrl(GamePageUrl(game.PlaceId)));
        CanRejoin = rejoin is not null && BuildRejoinUri(game.PlaceId, game.LastJobId) is not null;
        RejoinCommand = new RelayCommand(() =>
        {
            if (CanRejoin)
            {
                rejoin!(game);
            }
        });
    }

    public RecentGame Game { get; }
    public string Name => string.IsNullOrWhiteSpace(Game.Name) ? $"Place {Game.PlaceId}" : Game.Name;
    public string Subtitle => string.IsNullOrWhiteSpace(Game.Creator) ? $"PlaceId {Game.PlaceId}" : $"por {Game.Creator}";
    public string JoinedText => "Entrou: " + Game.LastJoinedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("pt-BR"))
                                + (Game.PlaySeconds >= 60 ? " · Jogado: " + FormatPlayTime(Game.PlaySeconds) : "");

    /// <summary>"45 min", "3 h 12 min".</summary>
    public static string FormatPlayTime(long seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{t.Minutes} min";
    }
    public ImageSource? Thumbnail { get; }
    public ICommand PlayCommand { get; }
    public ICommand OpenPageCommand { get; }
    public ICommand RejoinCommand { get; }
    public bool CanRejoin { get; }
    public System.Windows.Visibility RejoinVisibility => CanRejoin ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    /// <summary>
    /// Deep link para voltar a um servidor específico. Só aceita PlaceId numérico positivo e JobId no formato GUID,
    /// então nada estranho vai parar na linha de comando do Roblox. Null se os dados não forem válidos.
    /// </summary>
    public static string? BuildRejoinUri(string? placeId, string? jobId)
    {
        if (!long.TryParse(placeId, out var place) || place <= 0 || !Guid.TryParse(jobId, out var job))
        {
            return null;
        }

        return $"roblox://experiences/start?placeId={place}&gameInstanceId={job:D}";
    }

    /// <summary>Deep link que o cliente do Roblox aceita como argumento para abrir um place.</summary>
    public static string BuildLaunchUri(string placeId) => $"roblox://experiences/start?placeId={placeId}";

    public static string GamePageUrl(string placeId) => $"https://www.roblox.com/games/{placeId}";

    public static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });

    private static ImageSource? TryLoadImage(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.DecodePixelWidth = 480;
            image.EndInit();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or System.IO.IOException or UriFormatException)
        {
            return null;
        }
    }
}
