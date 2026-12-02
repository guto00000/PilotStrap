using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PilotStrap.Core.Configuration;

namespace PilotStrap.FreeStyle.Updates;

/// <summary>Uma release publicada no GitHub (só os campos que interessam).</summary>
public sealed record ReleaseEntry(string TagName, string HtmlUrl, bool Draft, bool Prerelease, DateTimeOffset? PublishedAt);

/// <summary>Versão nova do FreeStyle disponível para baixar.</summary>
public sealed record FreeStyleUpdate(Version Version, string ReleaseUrl, DateTimeOffset? PublishedAt);

/// <summary>
/// Procura uma versão nova do FreeStyle nas releases do GitHub (tags "freestyle-v*").
/// Só avisa e abre a página da release: nunca baixa nem troca o .exe sozinho (um .exe que se baixa e se substitui
/// é exatamente o comportamento que os antivírus tratam como suspeito). A Leagues não usa isso.
/// </summary>
public sealed class FreeStyleUpdateChecker
{
    public const string TagPrefix = "freestyle-v";
    public const string ReleasesApi = "https://api.github.com/repos/guto00000/PilotStrap/releases?per_page=30";
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly string _statePath;

    public FreeStyleUpdateChecker(IsolatedEnvironment env)
    {
        _statePath = Path.Combine(env.ConfigDirectory, "update-check.json");
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(FreeStyleUpdateChecker).Assembly.GetName().Version; // a própria edição (não quem iniciou o processo)
            return v is null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>"freestyle-v1.5.1" → 1.5.1. Outras tags (ex.: as da Leagues, "v1.3.0") → null.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || !tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var text = tag[TagPrefix.Length..];
        var dash = text.IndexOf('-');
        if (dash >= 0)
        {
            return null; // sufixos tipo "-beta" contam como pré-lançamento
        }

        return Version.TryParse(text, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    /// <summary>A maior release FreeStyle publicada (sem rascunho/pré-lançamento) acima da versão atual, ou null.</summary>
    public static FreeStyleUpdate? PickUpdate(IEnumerable<ReleaseEntry> releases, Version current)
    {
        FreeStyleUpdate? best = null;
        foreach (var r in releases)
        {
            if (r.Draft || r.Prerelease || ParseTag(r.TagName) is not { } v || v <= current)
            {
                continue;
            }

            if (best is null || v > best.Version)
            {
                best = new FreeStyleUpdate(v, r.HtmlUrl, r.PublishedAt);
            }
        }

        return best;
    }

    public static IReadOnlyList<ReleaseEntry> ParseReleases(string json)
    {
        var list = new List<ReleaseEntry>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var tag = el.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var url = el.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            if (tag is null || url is null || !url.StartsWith("https://github.com/guto00000/PilotStrap/", StringComparison.Ordinal))
            {
                continue;
            }

            DateTimeOffset? published = el.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String
                                        && DateTimeOffset.TryParse(p.GetString(), out var dt) ? dt : null;
            list.Add(new ReleaseEntry(tag, url,
                el.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True,
                el.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True,
                published));
        }

        return list;
    }

    /// <summary>
    /// Consulta o GitHub (no máximo a cada <see cref="CheckInterval"/>, a menos que <paramref name="force"/>).
    /// Sem rede ou com limite da API, devolve o último resultado salvo. Nunca lança.
    /// </summary>
    public async Task<FreeStyleUpdate?> CheckAsync(bool force = false, CancellationToken ct = default)
    {
        var current = CurrentVersion;
        var state = LoadState();

        if (!force && state is not null && DateTimeOffset.UtcNow - state.CheckedAtUtc < CheckInterval)
        {
            return FromState(state, current);
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"PilotStrap-FreeStyle/{current}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            var json = await http.GetStringAsync(ReleasesApi, ct);
            var update = PickUpdate(ParseReleases(json), current);
            SaveState(new UpdateState
            {
                CheckedAtUtc = DateTimeOffset.UtcNow,
                LatestVersion = update?.Version.ToString(),
                ReleaseUrl = update?.ReleaseUrl,
                PublishedAt = update?.PublishedAt
            });
            return update;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException)
        {
            return state is null ? null : FromState(state, current);
        }
    }

    private static FreeStyleUpdate? FromState(UpdateState state, Version current) =>
        Version.TryParse(state.LatestVersion, out var v) && v > current && state.ReleaseUrl is not null
            ? new FreeStyleUpdate(v, state.ReleaseUrl, state.PublishedAt)
            : null;

    private UpdateState? LoadState()
    {
        try
        {
            return File.Exists(_statePath) ? JsonSerializer.Deserialize<UpdateState>(File.ReadAllText(_statePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void SaveState(UpdateState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
        File.WriteAllText(_statePath, JsonSerializer.Serialize(state, JsonOptions));
    }

    private sealed class UpdateState
    {
        [JsonPropertyName("checkedAtUtc")] public DateTimeOffset CheckedAtUtc { get; set; }
        [JsonPropertyName("latestVersion")] public string? LatestVersion { get; set; }
        [JsonPropertyName("releaseUrl")] public string? ReleaseUrl { get; set; }
        [JsonPropertyName("publishedAt")] public DateTimeOffset? PublishedAt { get; set; }
    }
}
