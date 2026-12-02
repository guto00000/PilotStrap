using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PilotStrap.Core.Configuration;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>De onde veio a allowlist em uso.</summary>
public enum AllowlistSource
{
    /// <summary>Lista fixa do código (nunca conseguiu buscar a do Roblox).</summary>
    BuiltIn,

    /// <summary>Cópia salva da lista publicada pelo Roblox.</summary>
    Live
}

public sealed record AllowlistSnapshot(IReadOnlySet<string> Flags, AllowlistSource Source, DateTimeOffset? FetchedAtUtc);

/// <summary>
/// Allowlist de FastFlags que o Roblox publica ("DFStringAllowedPublicFlags" nas configurações do PCDesktopClient).
/// Só o FreeStyle usa. É só uma lista de nomes: nada é baixado para dentro do Roblox. Busca no máximo uma vez a cada
/// <see cref="RefreshInterval"/>, guarda em Config\flag-allowlist.json e, sem rede, usa a cópia salva ou a lista fixa.
/// </summary>
public sealed partial class LiveFlagAllowlist
{
    public const string SettingsUrl = "https://clientsettingscdn.roblox.com/v2/settings/application/PCDesktopClient";
    public const string SettingName = "DFStringAllowedPublicFlags";
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);
    public const int MaxFlags = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _cachePath;

    public LiveFlagAllowlist(IsolatedEnvironment env)
    {
        _cachePath = CachePath(env);
    }

    public static string CachePath(IsolatedEnvironment env) => Path.Combine(env.ConfigDirectory, "flag-allowlist.json");

    [GeneratedRegex(@"^(D|S)?F(Flag|Int|String|Log)[A-Za-z0-9_]{1,120}$")]
    private static partial Regex FlagNameRegex();

    public static bool IsValidFlagName(string? name) => name is not null && FlagNameRegex().IsMatch(name);

    /// <summary>
    /// Lê a resposta de <see cref="SettingsUrl"/>: applicationSettings.DFStringAllowedPublicFlags = base64 de
    /// {"Signature": "...", "Allowed": [...]}. Devolve null se o formato mudou ou vier algo estranho (nome inválido,
    /// lista vazia ou grande demais): nesse caso continua valendo a lista anterior.
    /// </summary>
    public static IReadOnlySet<string>? ParseSettingsResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("applicationSettings", out var settings)
                || !settings.TryGetProperty(SettingName, out var value)
                || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(value.GetString()!));
            using var inner = JsonDocument.Parse(payload);
            if (!inner.RootElement.TryGetProperty("Allowed", out var allowed) || allowed.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in allowed.EnumerateArray())
            {
                var name = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                if (!IsValidFlagName(name))
                {
                    return null;
                }

                set.Add(name!);
            }

            return set.Count is > 0 and <= MaxFlags ? set : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A lista em uso agora (sem rede): a cópia salva do Roblox, senão a lista fixa.</summary>
    public AllowlistSnapshot Current()
    {
        var cache = LoadCache();
        return cache?.ToSet() is { } set
            ? new AllowlistSnapshot(set, AllowlistSource.Live, cache.FetchedAtUtc)
            : new AllowlistSnapshot(FreeStyleVisualProfiles.RobloxAllowedFlags, AllowlistSource.BuiltIn, null);
    }

    /// <summary>
    /// Atualiza a cópia salva se ela tiver mais de <see cref="RefreshInterval"/> (ou se <paramref name="force"/>).
    /// Nunca lança; sem rede devolve a lista que já estava em uso.
    /// </summary>
    public async Task<AllowlistSnapshot> RefreshAsync(bool force = false, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        var cache = LoadCache();
        if (!force && cache is not null && DateTimeOffset.UtcNow - cache.FetchedAtUtc < RefreshInterval)
        {
            return Current();
        }

        try
        {
            using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = TimeSpan.FromSeconds(5);
            var json = await http.GetStringAsync(SettingsUrl, ct);
            if (ParseSettingsResponse(json) is { } flags)
            {
                SaveCache(new CacheFile
                {
                    FetchedAtUtc = DateTimeOffset.UtcNow,
                    Allowed = flags.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                });
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            // sem rede: segue com o que já tinha
        }

        return Current();
    }

    private CacheFile? LoadCache()
    {
        try
        {
            return File.Exists(_cachePath) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(_cachePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void SaveCache(CacheFile cache)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
        var tmp = _cachePath + ".part";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cache, JsonOptions));
        File.Move(tmp, _cachePath, overwrite: true);
    }

    private sealed class CacheFile
    {
        [JsonPropertyName("fetchedAtUtc")] public DateTimeOffset FetchedAtUtc { get; set; }
        [JsonPropertyName("allowed")] public List<string>? Allowed { get; set; }

        /// <summary>Cópia salva só vale se ainda passar na mesma validação (arquivo editado à mão = ignorado).</summary>
        public IReadOnlySet<string>? ToSet()
        {
            if (Allowed is null || Allowed.Count is 0 or > MaxFlags || !Allowed.All(IsValidFlagName))
            {
                return null;
            }

            return new HashSet<string>(Allowed, StringComparer.OrdinalIgnoreCase);
        }
    }
}
