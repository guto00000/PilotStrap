using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

public static partial class RobloxActivityWatcher
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private static readonly ConcurrentDictionary<string, GameMetadata> MetadataCache = new(StringComparer.Ordinal);

    // Ex.: 2026-12-01T12:34:56.789Z,12.3,1a2b,6 [FLog::Output] ! Joining game '<jobId>' place 1818 at 128.116.1.2
    [GeneratedRegex(@"! Joining game '(?<job>[0-9a-fA-F\-]{36})' place (?<place>\d+) at (?<ip>[0-9\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex JoinRegex();

    [GeneratedRegex(@"UDMUX Address\s*=\s*(?<ip>[0-9\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ServerIpRegex();

    /// <summary>Linhas que o cliente escreve ao sair da partida.</summary>
    private static readonly string[] DisconnectMarkers =
    {
        "Time to disconnect replication data",
        "leaveUGCGameInternal"
    };

    private const string PlayerProcessName = "RobloxPlayerBeta";

    public static ServerSessionInfo? TryReadLatestSession()
    {
        // Só existe "jogo atual" enquanto o cliente está aberto; sem isso o último log
        // (de horas atrás) continuaria aparecendo como sessão ativa no app e no Discord.
        if (!IsPlayerRunning())
        {
            return null;
        }

        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox",
            "logs");

        if (!Directory.Exists(logsDir))
        {
            return null;
        }

        var logs = new DirectoryInfo(logsDir).GetFiles("*.log");
        var latestLog = logs.Where(f => f.Name.Contains("_Player_", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(f => f.LastWriteTimeUtc)
                            .FirstOrDefault()
                        ?? logs.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();

        if (latestLog is null)
        {
            return null;
        }

        try
        {
            using var fs = new FileStream(latestLog.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            var content = reader.ReadToEnd();
            return ParseLog(content, latestLog.FullName, new DateTimeOffset(latestLog.CreationTimeUtc, TimeSpan.Zero));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Extrai a sessão atual de um log do cliente. Retorna null se não houver entrada em jogo
    /// ou se o jogador já saiu da última partida. O horário de início é o da linha de entrada
    /// (não o horário da leitura), para o cronômetro do Discord não reiniciar a cada atualização.
    /// </summary>
    public static ServerSessionInfo? ParseLog(string content, string logPath, DateTimeOffset fallbackStartUtc)
    {
        var joins = JoinRegex().Matches(content);
        if (joins.Count == 0)
        {
            return null;
        }

        var join = joins[^1];
        int afterJoin = join.Index + join.Length;

        foreach (var marker in DisconnectMarkers)
        {
            if (content.IndexOf(marker, afterJoin, StringComparison.Ordinal) >= 0)
            {
                return null;
            }
        }

        var ip = join.Groups["ip"].Value;
        var udmux = ServerIpRegex().Matches(content[afterJoin..]);
        if (udmux.Count > 0)
        {
            ip = udmux[^1].Groups["ip"].Value;
        }

        return new ServerSessionInfo(
            join.Groups["place"].Value,
            join.Groups["job"].Value,
            string.IsNullOrEmpty(ip) ? "N/A" : ip,
            logPath,
            ParseLineTimestamp(content, join.Index) ?? fallbackStartUtc);
    }

    /// <summary>Todas as entradas em partida de um log (teleports geram várias), na ordem do arquivo.</summary>
    public static IReadOnlyList<ServerSessionInfo> ParseAllJoins(string content, string logPath, DateTimeOffset fallbackStartUtc)
    {
        var result = new List<ServerSessionInfo>();
        foreach (Match join in JoinRegex().Matches(content))
        {
            result.Add(new ServerSessionInfo(
                join.Groups["place"].Value,
                join.Groups["job"].Value,
                join.Groups["ip"].Value,
                logPath,
                ParseLineTimestamp(content, join.Index) ?? fallbackStartUtc));
        }

        return result;
    }

    private static DateTimeOffset? ParseLineTimestamp(string content, int indexInLine)
    {
        int lineStart = indexInLine == 0 ? 0 : content.LastIndexOf('\n', indexInLine - 1) + 1;
        int comma = content.IndexOf(',', lineStart);
        if (comma <= lineStart || comma - lineStart > 40)
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            content.AsSpan(lineStart, comma - lineStart),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    public static bool IsPlayerRunning()
    {
        var processes = Process.GetProcessesByName(PlayerProcessName);
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }

    public static async Task<ServerSessionInfo?> TryResolveLatestSessionAsync(CancellationToken ct = default)
    {
        var session = TryReadLatestSession();
        if (session is null || !long.TryParse(session.PlaceId, out _))
        {
            return session;
        }

        var meta = await ResolveGameMetadataAsync(session.PlaceId, ct);
        return meta is null
            ? session
            : session with
            {
                UniverseId = meta.UniverseId,
                GameName = meta.Name,
                GameIconUrl = meta.IconUrl,
                CreatorName = meta.Creator
            };
    }

    /// <summary>
    /// Nome, criador, ícone quadrado e thumbnail 16:9 de um place (APIs públicas do Roblox, sem login).
    /// Fica em cache por place durante a execução. Retorna null se a API falhar.
    /// </summary>
    public static async Task<GameMetadata?> ResolveGameMetadataAsync(string placeId, CancellationToken ct = default)
    {
        if (!long.TryParse(placeId, out _))
        {
            return null;
        }

        if (MetadataCache.TryGetValue(placeId, out var cached))
        {
            return cached;
        }

        try
        {
            var uniJson = await Http.GetStringAsync($"https://apis.roblox.com/universes/v1/places/{placeId}/universe", ct);
            using var uniDoc = JsonDocument.Parse(uniJson);
            if (!uniDoc.RootElement.TryGetProperty("universeId", out var uniProp) || uniProp.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            var universeId = uniProp.GetInt64().ToString(CultureInfo.InvariantCulture);
            string gameName = $"Place {placeId}";
            string creatorName = string.Empty;

            var gameJson = await Http.GetStringAsync($"https://games.roblox.com/v1/games?universeIds={universeId}", ct);
            using (var gameDoc = JsonDocument.Parse(gameJson))
            {
                if (gameDoc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.GetArrayLength() > 0)
                {
                    var item = dataArr[0];
                    if (item.TryGetProperty("name", out var nameProp))
                    {
                        gameName = nameProp.GetString() ?? gameName;
                    }

                    if (item.TryGetProperty("creator", out var creatorProp) && creatorProp.TryGetProperty("name", out var cname))
                    {
                        creatorName = cname.GetString() ?? string.Empty;
                    }
                }
            }

            var iconUrl = await TryGetFirstImageUrlAsync(
                $"https://thumbnails.roblox.com/v1/games/icons?universeIds={universeId}&returnPolicy=PlaceHolder&size=512x512&format=Png&isCircular=false",
                nested: false, ct);
            var thumbUrl = await TryGetFirstImageUrlAsync(
                $"https://thumbnails.roblox.com/v1/games/multiget/thumbnails?universeIds={universeId}&countPerUniverse=1&defaults=true&size=768x432&format=Png&isCircular=false",
                nested: true, ct);

            var meta = new GameMetadata(universeId, gameName, iconUrl, creatorName, thumbUrl);
            MetadataCache[placeId] = meta;
            return meta;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<string> TryGetFirstImageUrlAsync(string url, bool nested, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
            if (!doc.RootElement.TryGetProperty("data", out var arr) || arr.GetArrayLength() == 0)
            {
                return string.Empty;
            }

            var item = arr[0];
            if (nested)
            {
                if (!item.TryGetProperty("thumbnails", out var thumbs) || thumbs.GetArrayLength() == 0)
                {
                    return string.Empty;
                }

                item = thumbs[0];
            }

            return item.TryGetProperty("imageUrl", out var u) ? u.GetString() ?? string.Empty : string.Empty;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return string.Empty;
        }
    }
}

public sealed record GameMetadata(string UniverseId, string Name, string IconUrl, string Creator, string ThumbnailUrl);
