using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

/// <summary>
/// Cliente mínimo do IPC local do Discord (named pipe discord-ipc-N). Nunca lança exceção para quem
/// chama: se o Discord fechar, a conexão é descartada e refeita no próximo <see cref="TryConnect"/>.
/// </summary>
public sealed class DiscordRichPresencePipe : IDisposable
{
    /// <summary>
    /// Application ID do app oficial "Pilot strap" no Discord (discord.com/developers). O nome desse
    /// app aparece como "Jogando …"; o logo precisa estar em Rich Presence › Art Assets como "pilotstrap_logo".
    /// Pode ser trocado por usuário em launcher.json (DiscordApplicationId).
    /// </summary>
    public const string DefaultClientId = "1577304071440961769";
    public const string LeaguesState = "Jogando via PilotStrap (LEAGUE)";
    public const string LeaguesDetails = "Leagues Edition | 240 FPS Cap";
    public const string FreeStyleState = "Jogando via PilotStrap (FREESTYLE)";
    public const string FreeStyleDetails = "FREESTYLE EDITION - NOT FOR ANY SERIUS GAME TYPE";
    public const string LogoAssetKey = "pilotstrap_logo";
    public const string JoinButtonLabel = "Entrar no Servidor";
    public const string GamePageButtonLabel = "Página do Jogo";

    private const int MaxTextLength = 128;
    private const int MaxButtonLabelLength = 32;

    private readonly string _clientId;
    private readonly object _sync = new();
    private NamedPipeClientStream? _pipe;
    private string? _lastActivityKey;
    private DateTimeOffset _nextConnectAttemptUtc = DateTimeOffset.MinValue;

    public DiscordRichPresencePipe(string clientId = DefaultClientId)
    {
        _clientId = string.IsNullOrWhiteSpace(clientId) ? DefaultClientId : clientId;
    }

    public bool IsConnected => _pipe is { IsConnected: true };

    public static (string Details, string State, string LargeText) GetPresenceForEdition(EditionKind edition)
    {
        return edition switch
        {
            EditionKind.Leagues => (LeaguesDetails, LeaguesState, "PilotStrap — LEAGUES EDITION"),
            EditionKind.FreeStyle => (FreeStyleDetails, FreeStyleState, FreeStyleDetails),
            _ => ("PilotStrap", "dead pilot", "PilotStrap")
        };
    }

    /// <summary>Tag curta da edição, exibida no ícone pequeno da presença.</summary>
    public static string GetEditionTag(EditionKind edition) => edition switch
    {
        EditionKind.Leagues => "PilotStrap LEAGUE • 240 FPS Cap",
        EditionKind.FreeStyle => "PilotStrap FREESTYLE • NOT FOR ANY SERIUS GAME TYPE",
        _ => "PilotStrap"
    };

    public bool TryConnect(string? clientId = null)
    {
        lock (_sync)
        {
            if (IsConnected)
            {
                return true;
            }

            DropConnection();

            // Sem Discord aberto, cada tentativa custa ~1,5s (10 slots × 150ms): espera 30s entre tentativas.
            if (DateTimeOffset.UtcNow < _nextConnectAttemptUtc)
            {
                return false;
            }

            _nextConnectAttemptUtc = DateTimeOffset.UtcNow.AddSeconds(30);

            for (int i = 0; i < 10; i++)
            {
                NamedPipeClientStream? pipe = null;
                try
                {
                    pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                    pipe.Connect(150);
                    _pipe = pipe;
                    SendFrameUnsafe(0, JsonSerializer.Serialize(new { v = 1, client_id = clientId ?? _clientId }));

                    // Espera o READY antes de mandar SET_ACTIVITY (senão o Discord pode ignorar).
                    if (!TryReadFrame(pipe, TimeSpan.FromSeconds(1.5)))
                    {
                        DropConnection();
                        continue;
                    }

                    _nextConnectAttemptUtc = DateTimeOffset.MinValue;
                    return true;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
                {
                    if (ReferenceEquals(_pipe, pipe))
                    {
                        DropConnection();
                    }
                    else
                    {
                        pipe?.Dispose();
                    }
                }
            }

            return false;
        }
    }

    public void UpdateEditionPresence(EditionKind edition)
    {
        var (details, state, largeText) = GetPresenceForEdition(edition);
        UpdatePresence(details, state, largeText);
    }

    public void UpdateGameSessionPresence(EditionKind edition, ServerSessionInfo? session, bool showJoinButton = true, bool showGame = true)
    {
        if (session is null || string.IsNullOrWhiteSpace(session.PlaceId) || !long.TryParse(session.PlaceId, out _))
        {
            UpdateEditionPresence(edition);
            return;
        }

        var key = $"game|{edition}|{session.PlaceId}|{session.JobId}|{session.GameName}|{session.GameIconUrl}|{session.ServerLocation}|{showJoinButton}|{showGame}";
        SendActivity(key, BuildGameActivityJson(edition, session, Environment.ProcessId, showJoinButton, showGame));
    }

    /// <summary>Texto mostrado no lugar do jogo quando o jogador esconde qual jogo está aberto.</summary>
    public const string HiddenGameDetails = "Jogando Roblox";

    /// <param name="showJoinButton">Falso: sem o botão "Entrar no Servidor" (ninguém entra no seu servidor pelo Discord).</param>
    /// <param name="showGame">Falso: não diz qual jogo (sem nome, ícone, criador nem botões).</param>
    public static string BuildGameActivityJson(EditionKind edition, ServerSessionInfo session, int pid, bool showJoinButton = true, bool showGame = true)
    {
        var details = Clamp(!showGame ? HiddenGameDetails
            : !string.IsNullOrWhiteSpace(session.GameName)
                ? session.GameName
                : $"Roblox (Place {session.PlaceId})");

        var state = edition == EditionKind.Leagues ? LeaguesState : FreeStyleState;
        var hasIcon = showGame && !string.IsNullOrWhiteSpace(session.GameIconUrl);

        var buttons = new List<object>();
        if (showGame && showJoinButton && !string.IsNullOrWhiteSpace(session.JobId) && Guid.TryParse(session.JobId, out _))
        {
            // O Discord só aceita links http(s) em botões; esta página do Roblox abre o cliente
            // direto no mesmo servidor (mesmo formato usado por outros bootstrappers).
            buttons.Add(new
            {
                label = ClampLabel(JoinButtonLabel),
                url = BuildJoinServerUrl(session.PlaceId, session.JobId)
            });
        }

        if (showGame)
        {
            buttons.Add(new
            {
                label = ClampLabel(GamePageButtonLabel),
                url = $"https://www.roblox.com/games/{session.PlaceId}"
            });
        }

        return JsonSerializer.Serialize(new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid,
                activity = new
                {
                    // 0 = jogo do Roblox (aparece como "Jogando …").
                    type = 0,
                    // 2 = a lista de membros mostra o "details" (o nome do jogo) em vez do nome do app.
                    status_display_type = 2,
                    details,
                    state,
                    timestamps = new
                    {
                        start = session.DetectedAtUtc.ToUnixTimeSeconds()
                    },
                    assets = new
                    {
                        large_image = hasIcon ? session.GameIconUrl : LogoAssetKey,
                        large_text = Clamp(showGame ? BuildGameLargeText(details, session.CreatorName, edition) : GetEditionTag(edition)),
                        small_image = LogoAssetKey,
                        // O local do servidor só aparece se o jogo aparece (quem esconde o jogo não mostra onde está).
                        small_text = Clamp(showGame && session.ServerLocation is { } where ? $"Servidor: {where}" : GetEditionTag(edition))
                    },
                    buttons
                }
            },
            nonce = Guid.NewGuid().ToString("N")
        });
    }

    /// <summary>Texto do ícone grande: jogo, criador e o strap em uso.</summary>
    public static string BuildGameLargeText(string gameName, string? creator, EditionKind edition)
    {
        var strap = edition == EditionKind.Leagues ? "PilotStrap LEAGUE" : "PilotStrap FREESTYLE";
        return string.IsNullOrWhiteSpace(creator)
            ? $"{gameName} • via {strap}"
            : $"{gameName} • por {creator} • via {strap}";
    }

    public static string BuildJoinServerUrl(string placeId, string jobId) =>
        $"https://www.roblox.com/games/start?placeId={Uri.EscapeDataString(placeId)}&gameInstanceId={Uri.EscapeDataString(jobId)}";

    public void UpdatePresence(string details, string state, string largeText = "PilotStrap • dead pilot")
    {
        var payload = JsonSerializer.Serialize(new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid = Environment.ProcessId,
                activity = new
                {
                    details = Clamp(details),
                    state = Clamp(state),
                    assets = new
                    {
                        large_image = LogoAssetKey,
                        large_text = Clamp(largeText)
                    }
                }
            },
            nonce = Guid.NewGuid().ToString("N")
        });

        SendActivity($"edition|{details}|{state}|{largeText}", payload);
    }

    /// <summary>Remove a presença do perfil (usado ao desligar o RPC e ao fechar o app).</summary>
    public void ClearPresence()
    {
        var payload = JsonSerializer.Serialize(new
        {
            cmd = "SET_ACTIVITY",
            args = new { pid = Environment.ProcessId, activity = (object?)null },
            nonce = Guid.NewGuid().ToString("N")
        });

        SendActivity("clear", payload);
    }

    private void SendActivity(string key, string payload)
    {
        lock (_sync)
        {
            // O Discord limita SET_ACTIVITY (~5 a cada 20s); não reenvia o mesmo estado a cada poll.
            if (!IsConnected || string.Equals(key, _lastActivityKey, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                SendFrameUnsafe(1, payload);
                _lastActivityKey = key;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                DropConnection();
            }
        }
    }

    private void SendFrameUnsafe(int opcode, string jsonPayload)
    {
        var pipe = _pipe ?? throw new InvalidOperationException("Pipe do Discord não conectado.");
        var body = Encoding.UTF8.GetBytes(jsonPayload);
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), body.Length);
        body.CopyTo(frame, 8);
        pipe.Write(frame, 0, frame.Length);
        pipe.Flush();
    }

    private static bool TryReadFrame(NamedPipeClientStream pipe, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            var header = new byte[8];
            pipe.ReadExactlyAsync(header, cts.Token).AsTask().GetAwaiter().GetResult();
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
            if (length is < 0 or > 1024 * 1024)
            {
                return false;
            }

            var body = new byte[length];
            pipe.ReadExactlyAsync(body, cts.Token).AsTask().GetAwaiter().GetResult();
            var opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            return opcode == 1; // FRAME (READY); opcode 2 = CLOSE (client_id inválido etc.)
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or EndOfStreamException)
        {
            return false;
        }
    }

    private void DropConnection()
    {
        try
        {
            _pipe?.Dispose();
        }
        catch (IOException)
        {
        }

        _pipe = null;
        _lastActivityKey = null;
    }

    private static string Clamp(string text)
    {
        text = text.Trim();
        if (text.Length < 2)
        {
            text = text.PadRight(2, ' ');
        }

        return text.Length <= MaxTextLength ? text : text[..(MaxTextLength - 1)] + "…";
    }

    private static string ClampLabel(string label) =>
        label.Length <= MaxButtonLabelLength ? label : label[..MaxButtonLabelLength];

    public void Dispose()
    {
        lock (_sync)
        {
            if (IsConnected)
            {
                try
                {
                    SendFrameUnsafe(1, JsonSerializer.Serialize(new
                    {
                        cmd = "SET_ACTIVITY",
                        args = new { pid = Environment.ProcessId, activity = (object?)null },
                        nonce = Guid.NewGuid().ToString("N")
                    }));
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                }
            }

            DropConnection();
        }
    }
}
