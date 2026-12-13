using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Windows.Media.Control;

namespace PilotStrap.FreeStyle.Play;

/// <param name="Position">Posição que o Spotify informou em <paramref name="PositionAt"/>.</param>
public sealed record NowPlaying(
    string Title, string Artist, string Album, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, DateTimeOffset PositionAt)
{
    /// <summary>Identifica a faixa (para só rebaixar a capa quando ela muda).</summary>
    public string TrackKey => $"{Title}\n{Artist}\n{Album}";

    /// <summary>Onde a música está agora: o Spotify só avisa a posição de vez em quando; o resto é relógio.</summary>
    public TimeSpan PositionNow(DateTimeOffset now)
    {
        var at = IsPlaying && now > PositionAt ? Position + (now - PositionAt) : Position;
        return at < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && at > Duration ? Duration : at;
    }

    /// <summary>0..1 para a barrinha de progresso (0 se o Spotify não deu a duração).</summary>
    public double Progress(DateTimeOffset now) =>
        Duration > TimeSpan.Zero ? PositionNow(now).TotalSeconds / Duration.TotalSeconds : 0;

    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}

/// <summary>
/// Spotify pelo controle de mídia do Windows (o mesmo das teclas de mídia):
/// sem login, sem chave de API e sem falar com a rede. Só enxerga o app do Spotify aberto no PC.
/// </summary>
public sealed class SpotifyNowPlaying
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    // App da Store: "SpotifyAB.SpotifyMusic_...!Spotify"; instalador clássico: "Spotify.exe".
    public static bool IsSpotify(string? appId) =>
        appId?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>O Spotify está instalado (registrou o link spotify:)?</summary>
    public static bool IsInstalled()
    {
        using var key = Registry.ClassesRoot.OpenSubKey("spotify");
        return key is not null;
    }

    /// <summary>Abre (ou traz para a frente) o app do Spotify.</summary>
    public static void Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Spotify desinstalado entre a checagem e o clique.
        }
    }

    private async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        return _manager.GetSessions().FirstOrDefault(s => IsSpotify(s.SourceAppUserModelId));
    }

    /// <summary>null quando o Spotify não está aberto (ou o Windows não deu acesso ao controle de mídia).</summary>
    public async Task<NowPlaying?> ReadAsync()
    {
        try
        {
            var session = await SessionAsync();
            if (session is null)
                return null;
            var props = await session.TryGetMediaPropertiesAsync();
            var timeline = session.GetTimelineProperties();
            var playing = session.GetPlaybackInfo().PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new NowPlaying(props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "", playing,
                timeline.Position, timeline.EndTime - timeline.StartTime, timeline.LastUpdatedTime);
        }
        catch (Exception)
        {
            return null; // WinRT indisponível/ocupado: o player mostra "Spotify fechado".
        }
    }

    /// <summary>Capa da música atual (JPEG/PNG) ou null.</summary>
    public async Task<byte[]?> ReadCoverAsync()
    {
        try
        {
            var session = await SessionAsync();
            if (session is null)
                return null;
            var thumb = (await session.TryGetMediaPropertiesAsync()).Thumbnail;
            if (thumb is null)
                return null;
            using var stream = (await thumb.OpenReadAsync()).AsStreamForRead();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            return copy.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public Task PlayPauseAsync() => SendAsync(s => s.TryTogglePlayPauseAsync().AsTask());
    public Task NextAsync() => SendAsync(s => s.TrySkipNextAsync().AsTask());
    public Task PreviousAsync() => SendAsync(s => s.TrySkipPreviousAsync().AsTask());

    private async Task SendAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        try
        {
            var session = await SessionAsync();
            if (session is not null)
                await command(session);
        }
        catch (Exception)
        {
            // Spotify fechou entre a leitura e o clique: nada a fazer.
        }
    }
}
