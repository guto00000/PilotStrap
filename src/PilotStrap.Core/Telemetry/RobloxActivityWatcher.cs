using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

public static partial class RobloxActivityWatcher
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private static readonly ConcurrentDictionary<string, (string UniverseId, string GameName, string GameIconUrl, string CreatorName)> MetadataCache =
        new(StringComparer.Ordinal);

    [GeneratedRegex(@"place\s+(?<place>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceRegex();

    [GeneratedRegex(@"Joining game '(?<job>[0-9a-fA-F\-]{36})'", RegexOptions.IgnoreCase)]
    private static partial Regex JobRegex();

    [GeneratedRegex(@"UDMUX Address\s*=\s*(?<ip>[0-9\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ServerIpRegex();

    public static ServerSessionInfo? TryReadLatestSession()
    {
        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox",
            "logs");

        if (!Directory.Exists(logsDir))
        {
            return null;
        }

        var latestLog = new DirectoryInfo(logsDir)
            .GetFiles("*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();

        if (latestLog is null)
        {
            return null;
        }

        try
        {
            using var fs = new FileStream(latestLog.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var content = reader.ReadToEnd();

            var placeMatches = PlaceRegex().Matches(content);
            var jobMatches = JobRegex().Matches(content);
            var ipMatches = ServerIpRegex().Matches(content);

            var place = placeMatches.Count > 0 ? placeMatches[^1].Groups["place"].Value : string.Empty;
            var job = jobMatches.Count > 0 ? jobMatches[^1].Groups["job"].Value : string.Empty;
            var ip = ipMatches.Count > 0 ? ipMatches[^1].Groups["ip"].Value : string.Empty;

            if (string.IsNullOrEmpty(place) && string.IsNullOrEmpty(ip))
            {
                return null;
            }

            return new ServerSessionInfo(
                string.IsNullOrEmpty(place) ? "Desconhecido" : place,
                string.IsNullOrEmpty(job) ? "N/A" : job,
                string.IsNullOrEmpty(ip) ? "N/A" : ip,
                latestLog.FullName,
                DateTimeOffset.UtcNow);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<ServerSessionInfo?> TryResolveLatestSessionAsync(CancellationToken ct = default)
    {
        var session = TryReadLatestSession();
        if (session is null || !long.TryParse(session.PlaceId, out _))
        {
            return session;
        }

        if (MetadataCache.TryGetValue(session.PlaceId, out var cached))
        {
            return session with
            {
                UniverseId = cached.UniverseId,
                GameName = cached.GameName,
                GameIconUrl = cached.GameIconUrl,
                CreatorName = cached.CreatorName
            };
        }

        try
        {
            var uniJson = await Http.GetStringAsync($"https://apis.roblox.com/universes/v1/places/{session.PlaceId}/universe", ct);
            using var uniDoc = JsonDocument.Parse(uniJson);
            if (!uniDoc.RootElement.TryGetProperty("universeId", out var uniProp))
            {
                return session;
            }

            var universeId = uniProp.GetInt64().ToString();
            string gameName = $"Place {session.PlaceId}";
            string creatorName = string.Empty;
            string iconUrl = string.Empty;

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

            var iconJson = await Http.GetStringAsync(
                $"https://thumbnails.roblox.com/v1/games/icons?universeIds={universeId}&returnPolicy=PlaceHolder&size=512x512&format=Png&isCircular=false",
                ct);
            using (var iconDoc = JsonDocument.Parse(iconJson))
            {
                if (iconDoc.RootElement.TryGetProperty("data", out var iconArr) && iconArr.GetArrayLength() > 0)
                {
                    iconUrl = iconArr[0].TryGetProperty("imageUrl", out var urlProp)
                        ? urlProp.GetString() ?? string.Empty
                        : string.Empty;
                }
            }

            MetadataCache[session.PlaceId] = (universeId, gameName, iconUrl, creatorName);
            return session with
            {
                UniverseId = universeId,
                GameName = gameName,
                GameIconUrl = iconUrl,
                CreatorName = creatorName
            };
        }
        catch
        {
            return session;
        }
    }
}
