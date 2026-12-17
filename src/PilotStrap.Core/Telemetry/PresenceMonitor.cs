using System.IO;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

/// <summary>
/// Um único monitor por app (compartilhado entre a janela inicial e a de configurações): a cada
/// poucos segundos lê a partida atual, atualiza o Discord (strap + jogo) e grava o histórico.
/// Os eventos disparam fora da thread da UI.
/// </summary>
public sealed class PresenceMonitor : IDisposable
{
    private readonly EditionKind _edition;
    private readonly LauncherConfig _config;
    private readonly GameHistoryStore _history;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private DiscordRichPresencePipe _discord;
    private Task? _loop;

    public PresenceMonitor(EditionKind edition, LauncherConfig config, GameHistoryStore history)
    {
        _edition = edition;
        _config = config;
        _history = history;
        _discord = new DiscordRichPresencePipe(config.DiscordApplicationId ?? DiscordRichPresencePipe.DefaultClientId);
    }

    /// <summary>Sessão atual (null = fora de partida). Roblox aberto ou não: ver <see cref="IsRobloxRunning"/>.</summary>
    public event Action<ServerSessionInfo?>? SessionUpdated;

    public event Action? HistoryChanged;

    public ServerSessionInfo? Current { get; private set; }
    public bool IsRobloxRunning { get; private set; }
    public bool IsDiscordConnected => _discord.IsConnected;
    public GameHistoryStore History => _history;

    public void Start(TimeSpan? interval = null)
    {
        if (_loop is not null)
        {
            return;
        }

        var period = interval ?? TimeSpan.FromSeconds(5);
        _loop = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(period);
            do
            {
                await RefreshNowAsync();
            }
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false));
        });
    }

    /// <summary>
    /// Completa o "Continuar jogando" com os logs do Roblox. Só quando a tela de configurações abre (antes rodava
    /// em todo boot, varrendo todos os logs mesmo para quem só queria clicar em Jogar).
    /// </summary>
    public Task RefreshHistoryAsync() => Task.Run(SeedHistoryAsync);

    private async Task SeedHistoryAsync()
    {
        try
        {
            if (await _history.ImportFromRobloxLogsAsync(ct: _cts.Token))
            {
                HistoryChanged?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public async Task RefreshNowAsync()
    {
        if (_cts.IsCancellationRequested || !await _refreshGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            IsRobloxRunning = RobloxActivityWatcher.IsPlayerRunning();
            var session = IsRobloxRunning ? await RobloxActivityWatcher.TryResolveLatestSessionAsync(_cts.Token) : null;
            if (session is not null && _config.EnableServerRegionTelemetry)
            {
                session = session with { ServerLocation = await RobloxActivityWatcher.ResolveServerLocationAsync(session.ServerIp, _cts.Token) };
            }

            Current = session;

            if (session is { GameName: not null } && long.TryParse(session.PlaceId, out _))
            {
                var changed = _history.Upsert(new RecentGame
                {
                    PlaceId = session.PlaceId,
                    UniverseId = session.UniverseId,
                    Name = session.GameName,
                    Creator = session.CreatorName,
                    IconUrl = session.GameIconUrl,
                    LastJobId = session.JobId,
                    LastJoinedUtc = session.DetectedAtUtc
                });

                if (changed)
                {
                    TrySaveHistory();
                    HistoryChanged?.Invoke();
                    _ = Task.Run(SeedHistoryAsync); // completa a thumbnail 16:9 do jogo novo
                }
            }

            TrackPlayTime(session?.PlaceId, DateTimeOffset.UtcNow);
            UpdateDiscord(session);
            SessionUpdated?.Invoke(session);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private string? _playPlaceId;
    private DateTimeOffset _playLastTickUtc;
    private TimeSpan _playUnsaved;

    /// <summary>
    /// Soma o tempo entre dois ciclos seguidos no mesmo jogo. Pausa maior que 30 s (PC dormiu, app travou) não conta.
    /// Grava no disco a cada minuto jogado e quando a partida acaba, não a cada ciclo.
    /// </summary>
    private void TrackPlayTime(string? placeId, DateTimeOffset nowUtc)
    {
        if (placeId is not null && placeId == _playPlaceId && nowUtc - _playLastTickUtc is var elapsed && elapsed < TimeSpan.FromSeconds(30)
            && _history.AddPlayTime(placeId, elapsed))
        {
            _playUnsaved += elapsed;
        }

        if (_playUnsaved > TimeSpan.Zero && (placeId is null || placeId != _playPlaceId || _playUnsaved >= TimeSpan.FromMinutes(1)) && TrySaveHistory())
        {
            _playUnsaved = TimeSpan.Zero;
            HistoryChanged?.Invoke();
        }

        _playPlaceId = placeId;
        _playLastTickUtc = nowUtc;
    }

    /// <summary>Arquivo preso: tenta de novo no próximo ciclo, sem deixar de avisar quem espera o Roblox fechar.</summary>
    private bool TrySaveHistory()
    {
        try
        {
            _history.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void UpdateDiscord(ServerSessionInfo? session)
    {
        if (!_config.EnableDiscordRichPresence)
        {
            _discord.ClearPresence();
            return;
        }

        if (!_discord.TryConnect())
        {
            return;
        }

        if (!IsRobloxRunning)
        {
            // Fora do Roblox não existe "Jogando": limpa a presença em vez de mostrar status falso.
            _discord.ClearPresence();
            return;
        }

        _discord.UpdateGameSessionPresence(_edition, session, _config.DiscordShowJoinButton, _config.DiscordShowGame);
    }

    /// <summary>Troca o Application ID do Discord (reconecta com o novo app).</summary>
    public void ApplyDiscordApplicationId()
    {
        var old = _discord;
        _discord = new DiscordRichPresencePipe(_config.DiscordApplicationId ?? DiscordRichPresencePipe.DefaultClientId);
        old.Dispose();
        _ = RefreshNowAsync();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _discord.Dispose();
    }
}
