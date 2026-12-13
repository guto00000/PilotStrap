using Windows.Media.Control;

namespace PilotStrap.FreeStyle.Play;

public sealed record NowPlaying(string Title, string Artist, bool IsPlaying);

/// <summary>
/// Miniplayer do Spotify pelo controle de mídia do Windows (o mesmo das teclas de mídia):
/// sem login, sem chave de API e sem falar com a rede. Só enxerga o app do Spotify aberto no PC.
/// </summary>
public sealed class SpotifyNowPlaying
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    // App da Store: "SpotifyAB.SpotifyMusic_...!Spotify"; instalador clássico: "Spotify.exe".
    public static bool IsSpotify(string? appId) =>
        appId?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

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
            var playing = session.GetPlaybackInfo().PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new NowPlaying(props.Title ?? "", props.Artist ?? "", playing);
        }
        catch (Exception)
        {
            return null; // WinRT indisponível/ocupado: o miniplayer só some.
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
