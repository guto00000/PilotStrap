using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

public sealed class DiscordRichPresencePipe : IDisposable
{
    public const string DefaultClientId = "1005469189907173486";
    public const string LeaguesState = "Jogando via PilotStrap (LEAGUE)";
    public const string LeaguesDetails = "Leagues Edition | 240 FPS Cap";
    public const string FreeStyleState = "Jogando via PilotStrap (FREESTYLE)";
    public const string FreeStyleDetails = "FREESTYLE EDITION - NOT FOR ANY SERIUS GAME TYPE";

    private NamedPipeClientStream? _pipe;

    public static (string Details, string State, string LargeText) GetPresenceForEdition(EditionKind edition)
    {
        return edition switch
        {
            EditionKind.Leagues => (LeaguesDetails, LeaguesState, "PilotStrap — LEAGUES EDITION"),
            EditionKind.FreeStyle => (FreeStyleDetails, FreeStyleState, FreeStyleDetails),
            _ => ("PilotStrap", "Mango Inc / Pilot Store", "PilotStrap")
        };
    }

    public bool TryConnect(string clientId = DefaultClientId)
    {
        if (_pipe is { IsConnected: true })
        {
            return true;
        }

        for (int i = 0; i < 10; i++)
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(150);
                _pipe = pipe;
                SendFrame(0, JsonSerializer.Serialize(new { v = 1, client_id = clientId }));
                DrainHandshakeResponseAsync(pipe);
                return true;
            }
            catch
            {
                // Tenta próximo slot discord-ipc-N
            }
        }

        return false;
    }

    private static void DrainHandshakeResponseAsync(NamedPipeClientStream pipe)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var buf = new byte[4096];
                using var cts = new CancellationTokenSource(300);
                await pipe.ReadAsync(buf, cts.Token);
            }
            catch
            {
                // Ignora timeout de leitura inicial do handshake
            }
        });
    }

    public void UpdateEditionPresence(EditionKind edition)
    {
        var (details, state, largeText) = GetPresenceForEdition(edition);
        UpdatePresence(details, state, largeText);
    }

    public void UpdateGameSessionPresence(EditionKind edition, ServerSessionInfo? session)
    {
        if (session is null || string.IsNullOrWhiteSpace(session.PlaceId) || session.PlaceId == "Desconhecido")
        {
            UpdateEditionPresence(edition);
            return;
        }

        if (_pipe is null || !_pipe.IsConnected)
        {
            return;
        }

        var payload = BuildGameActivityJson(edition, session, Environment.ProcessId);
        SendFrame(1, payload);
    }

    public static string BuildGameActivityJson(EditionKind edition, ServerSessionInfo session, int pid)
    {
        var details = !string.IsNullOrWhiteSpace(session.GameName)
            ? session.GameName
            : $"Roblox (Place {session.PlaceId})";

        var state = edition == EditionKind.Leagues ? LeaguesState : FreeStyleState;
        var largeText = edition == EditionKind.Leagues
            ? "PilotStrap (LEAGUE) | 240 FPS Cap"
            : "PilotStrap (FREESTYLE) | NOT FOR ANY SERIUS GAME TYPE";

        var largeImage = !string.IsNullOrWhiteSpace(session.GameIconUrl)
            ? session.GameIconUrl
            : "pilotstrap_logo";

        var buttons = new List<object>();
        if (!string.IsNullOrWhiteSpace(session.JobId) && session.JobId != "N/A")
        {
            buttons.Add(new
            {
                label = "Entrar no Servidor",
                url = $"roblox://experiences/start?placeId={session.PlaceId}&gameInstanceId={session.JobId}"
            });
        }

        buttons.Add(new
        {
            label = "Página do Jogo",
            url = $"https://www.roblox.com/games/{session.PlaceId}"
        });

        return JsonSerializer.Serialize(new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid,
                activity = new
                {
                    details,
                    state,
                    timestamps = new
                    {
                        start = session.DetectedAtUtc.ToUnixTimeSeconds()
                    },
                    assets = new
                    {
                        large_image = largeImage,
                        large_text = largeText
                    },
                    buttons
                }
            },
            nonce = Guid.NewGuid().ToString("N")
        });
    }

    public void UpdatePresence(string details, string state, string largeText = "PilotStrap • Mango Inc / Pilot Store")
    {
        if (_pipe is null || !_pipe.IsConnected)
        {
            return;
        }

        var payload = JsonSerializer.Serialize(new
        {
            cmd = "SET_ACTIVITY",
            args = new
            {
                pid = Environment.ProcessId,
                activity = new
                {
                    details,
                    state,
                    assets = new
                    {
                        large_image = "pilotstrap_logo",
                        large_text = largeText
                    }
                }
            },
            nonce = Guid.NewGuid().ToString("N")
        });

        SendFrame(1, payload);
    }

    private void SendFrame(int opcode, string jsonPayload)
    {
        if (_pipe is null || !_pipe.IsConnected)
        {
            return;
        }

        var body = Encoding.UTF8.GetBytes(jsonPayload);
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), body.Length);
        _pipe.Write(header, 0, header.Length);
        _pipe.Write(body, 0, body.Length);
        _pipe.Flush();
    }

    public void Dispose() => _pipe?.Dispose();
}
