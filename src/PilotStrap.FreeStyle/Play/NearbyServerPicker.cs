using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PilotStrap.FreeStyle.Play;

/// <summary>Servidor público de um jogo. Ping = média de quem está nele, não a do jogador. Lugar vazio = desconhecido.</summary>
public sealed record GameServer(string Id, int Playing, int MaxPlayers, int? Ping, string City = "", string Country = "", string CountryCode = "")
{
    /// <summary>"Osasco, Brasil".</summary>
    public string Place => string.Join(", ", new[] { City, CountryName }.Where(p => p.Length > 0)) is { Length: > 0 } place ? place : "Lugar desconhecido";

    /// <summary>País no idioma do Windows; em inglês se o código não for de país.</summary>
    public string CountryName
    {
        get
        {
            try
            {
                return CountryCode.Length == 2 ? new System.Globalization.RegionInfo(CountryCode).DisplayName : Country;
            }
            catch (ArgumentException)
            {
                return Country;
            }
        }
    }
}

/// <summary>
/// Modo 0ms: antes de abrir, procura um servidor público do jogo no país do jogador e troca o link para entrar nele.
/// A lista de servidores vivos vem do Roblox; o país de cada um, da RoValra (mesma fonte do Fishstrap e do Froststrap).
/// Só o número do jogo e os ids dos servidores saem do PC: nada de cookie nem de conta. Sem resposta ou sem
/// servidor no país, o link fica como estava e quem escolhe é o Roblox.
/// </summary>
public static class NearbyServerPicker
{
    /// <summary>A RoValra aceita 50 ids por consulta.</summary>
    private const int DetailsBatch = 50;

    /// <summary>Vagas que precisam sobrar: o servidor pode encher enquanto o Roblox abre.</summary>
    private const int MinFreeSlots = 2;

    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(4);
    private static readonly HttpClient SharedHttp = new();

    /// <summary>
    /// Link que entra num servidor do país <paramref name="countryEnglishName"/> ("Brazil"), ou o próprio
    /// <paramref name="uri"/> se não for um pedido comum de jogo público ou se nada for encontrado a tempo.
    /// </summary>
    public static async Task<string?> PickAsync(string? uri, string countryEnglishName, string? avoidJobId = null, HttpClient? http = null)
    {
        if (PublicPlaceId(uri) is not { } placeId)
        {
            return uri;
        }

        using var cts = new CancellationTokenSource(MaxWait);
        try
        {
            var (live, _) = await ListAsync(placeId, http: http, ct: cts.Token);

            // "Ping" é a média de quem está no servidor. Dentro do país, o menor é o menos sobrecarregado;
            // servidor quase vazio fica por último.
            var best = live
                .Where(s => s.Country.Equals(countryEnglishName, StringComparison.OrdinalIgnoreCase) && s.MaxPlayers - s.Playing >= MinFreeSlots && !s.Id.Equals(avoidJobId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => s.Playing * 3 >= s.MaxPlayers)
                .ThenBy(s => s.Ping ?? int.MaxValue)
                .FirstOrDefault();
            return best is null ? uri : WithServer(uri!, best.Id);
        }
        catch (Exception ex) when (IsApiFailure(ex))
        {
            return uri; // API fora do ar, limite de consultas ou resposta estranha: abre do jeito normal
        }
    }

    /// <summary>
    /// Uma página (até 100) de servidores públicos com vaga, com o lugar de cada um, e o cursor da próxima página.
    /// Falha da lista do Roblox sobe para quem chamou; sem a RoValra os servidores vêm, só que sem o lugar.
    /// </summary>
    public static async Task<(IReadOnlyList<GameServer> Servers, string? NextCursor)> ListAsync(
        long placeId, string? cursor = null, HttpClient? http = null, CancellationToken ct = default)
    {
        http ??= SharedHttp;
        var page = cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}";
        var (live, next) = ParseServers(await http.GetStringAsync(
            $"https://games.roblox.com/v1/games/{placeId}/servers/Public?sortOrder=Desc&excludeFullGames=true&limit=100{page}", ct));

        async Task<List<GameServer>> PlacesOf(GameServer[] batch)
        {
            try
            {
                return ParsePlaces(await http.GetStringAsync(
                    $"https://apis.rovalra.com/v1/servers/details?place_id={placeId}&server_ids={string.Join(',', batch.Select(s => s.Id))}", ct));
            }
            catch (Exception ex) when (IsApiFailure(ex))
            {
                return [];
            }
        }

        var places = new Dictionary<string, GameServer>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in (await Task.WhenAll(live.Chunk(DetailsBatch).Select(PlacesOf))).SelectMany(p => p))
        {
            places[place.Id] = place;
        }

        return (live.Select(s => places.TryGetValue(s.Id, out var p) ? s with { City = p.City, Country = p.Country, CountryCode = p.CountryCode } : s).ToList(), next);
    }

    /// <summary>Sem rede, limite de consultas, demora ou resposta fora do formato esperado.</summary>
    public static bool IsApiFailure(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or FormatException or KeyNotFoundException;

    /// <summary>
    /// Número do jogo quando o link pede um servidor público qualquer. Null para servidor específico, privado,
    /// amigo, grupo ou formato desconhecido: nesses casos o destino já foi escolhido.
    /// </summary>
    public static long? PublicPlaceId(string? uri)
    {
        if (uri is null)
        {
            return null;
        }

        var query = uri;
        if (uri.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase))
        {
            query = LauncherUrl(uri) is { Success: true } m ? Uri.UnescapeDataString(m.Groups[1].Value) : "";
            if (Value(query, "request") != "RequestGame")
            {
                return null;
            }
        }
        else if (!uri.StartsWith("roblox://experiences/start?", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(Value(query, "isPlayTogetherGame"), "true", StringComparison.OrdinalIgnoreCase)
            || Value(query, "joinAttemptOrigin")?.Contains("friend", StringComparison.OrdinalIgnoreCase) == true)
        {
            return null;
        }

        string[] chosen = ["gameInstanceId", "gameId", "accessCode", "linkCode", "privateServerLinkCode", "reservedServerAccessCode", "userId", "conversationId"];
        return chosen.All(key => Value(query, key) is null) && long.TryParse(Value(query, "placeId"), out var id) && id > 0 ? id : null;
    }

    /// <summary>Número do jogo de qualquer link de entrada, mesmo com o servidor já escolhido. Null = abre só o app.</summary>
    public static long? AnyPlaceId(string? uri)
    {
        var query = uri ?? "";
        if (LauncherUrl(query) is { Success: true } m)
        {
            query = Uri.UnescapeDataString(m.Groups[1].Value);
        }

        return long.TryParse(Value(query, "placeId"), out var id) && id > 0 ? id : null;
    }

    /// <summary>Número do jogo a partir do que o jogador colou: só o número, o endereço da página ou um deep link.</summary>
    public static long? PlaceIdFromText(string text) =>
        Regex.Match(text.Trim(), @"^(\d+)$|roblox\.com/(?:[a-z-]+/)?games/(\d+)|[?&]placeId=(\d+)", RegexOptions.IgnoreCase) is { Success: true } m
        && long.TryParse(m.Groups.Values.Skip(1).First(g => g.Success).Value, out var id) && id > 0 ? id : null;

    private static string WithServer(string uri, string jobId)
    {
        if (!uri.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase))
        {
            return $"{uri}&gameInstanceId={jobId}";
        }

        var old = LauncherUrl(uri).Groups[1];
        var url = Regex.Replace(Uri.UnescapeDataString(old.Value), @"(?<=[?&]request=)RequestGame(?=&|$)", "RequestGameJob", RegexOptions.IgnoreCase) + $"&gameId={jobId}";
        return uri[..old.Index] + Uri.EscapeDataString(url) + uri[(old.Index + old.Length)..];
    }

    private static Match LauncherUrl(string uri) => Regex.Match(uri, @"placelauncherurl:([^+]+)", RegexOptions.IgnoreCase);

    private static string? Value(string query, string key) =>
        Regex.Match(query, $@"[?&]{key}=([^&]*)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;

    private static (List<GameServer> Servers, string? NextCursor) ParseServers(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var servers = doc.RootElement.GetProperty("data").EnumerateArray()
            .Where(s => Guid.TryParse(Text(s, "id"), out _)) // vai para a linha de comando do Roblox
            .Select(s => new GameServer(Text(s, "id"), Int(s, "playing") ?? 0, Int(s, "maxPlayers") ?? 0, Int(s, "ping")))
            .ToList();
        return (servers, Text(doc.RootElement, "nextPageCursor") is { Length: > 0 } next ? next : null);
    }

    private static List<GameServer> ParsePlaces(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("servers").EnumerateArray()
            .Select(s => new GameServer(Text(s, "server_id"), 0, 0, null, Text(s, "city"), Text(s, "country"), Text(s, "region_code")))
            .ToList();
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";

    /// <summary>O Roblox omite campos em servidor recém-criado.</summary>
    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? (int)p.GetDouble() : null;
}
