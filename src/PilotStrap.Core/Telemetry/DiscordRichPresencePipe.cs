using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

public sealed class DiscordRichPresencePipe : IDisposable
{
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

    public bool TryConnect(string clientId = "1289401234567890123")
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(150);
                _pipe = pipe;
                SendFrame(0, JsonSerializer.Serialize(new { v = 1, client_id = clientId }));
                return true;
            }
            catch
            {
                // Tenta próximo slot discord-ipc-N
            }
        }

        return false;
    }

    public void UpdateEditionPresence(EditionKind edition)
    {
        var (details, state, largeText) = GetPresenceForEdition(edition);
        UpdatePresence(details, state, largeText);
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
