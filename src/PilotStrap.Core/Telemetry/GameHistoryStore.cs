using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

/// <summary>
/// Histórico local dos últimos jogos ("Continuar jogando"). Fica em
/// %localappdata%\&lt;edição&gt;\History\recent-games.json e também pode ser semeado a partir dos
/// logs do próprio cliente (%localappdata%\Roblox\logs), sem login e sem API privada.
/// </summary>
public sealed class GameHistoryStore
{
    public const int MaxEntries = 12;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _sync = new();
    private List<RecentGame> _items;

    public GameHistoryStore(IsolatedEnvironment env)
        : this(Path.Combine(env.RootDirectory, "History", "recent-games.json"))
    {
    }

    public GameHistoryStore(string filePath)
    {
        FilePath = filePath;
        _items = Load(filePath);
    }

    public string FilePath { get; }

    public IReadOnlyList<RecentGame> Items
    {
        get
        {
            lock (_sync)
            {
                return _items.ToList();
            }
        }
    }

    /// <summary>Soma tempo jogado a um jogo do histórico. Retorna false se o jogo não está na lista.</summary>
    public bool AddPlayTime(string placeId, TimeSpan played)
    {
        if (played <= TimeSpan.Zero)
        {
            return false;
        }

        lock (_sync)
        {
            if (_items.FirstOrDefault(g => g.PlaceId == placeId) is not { } game)
            {
                return false;
            }

            game.PlaySeconds += (long)played.TotalSeconds;
            return true;
        }
    }

    /// <summary>Adiciona/atualiza um jogo (um por PlaceId), mais recente primeiro. Retorna true se mudou algo.</summary>
    public bool Upsert(RecentGame game)
    {
        if (!long.TryParse(game.PlaceId, out _))
        {
            return false;
        }

        lock (_sync)
        {
            var existing = _items.FirstOrDefault(g => g.PlaceId == game.PlaceId);
            if (existing is not null)
            {
                bool changed = false;
                if (game.LastJoinedUtc > existing.LastJoinedUtc)
                {
                    existing.LastJoinedUtc = game.LastJoinedUtc;
                    existing.LastJobId = game.LastJobId ?? existing.LastJobId;
                    changed = true;
                }

                changed |= Merge(existing, game);
                if (!changed)
                {
                    return false;
                }
            }
            else
            {
                _items.Add(game);
            }

            _items = _items.OrderByDescending(g => g.LastJoinedUtc).Take(MaxEntries).ToList();
            return true;
        }
    }

    public void Save()
    {
        lock (_sync)
        {
            var json = JsonSerializer.Serialize(_items, JsonOptions);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".part";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        }
    }

    /// <summary>Lê as entradas em partida dos logs mais recentes do cliente (mais recente primeiro, sem repetir place).</summary>
    public static IReadOnlyList<ServerSessionInfo> ScanRobloxLogs(string logsDirectory, int maxFiles = 40)
    {
        if (!Directory.Exists(logsDirectory))
        {
            return Array.Empty<ServerSessionInfo>();
        }

        var joins = new List<ServerSessionInfo>();
        var files = new DirectoryInfo(logsDirectory).GetFiles("*.log")
            .Where(f => f.Name.Contains("_Player_", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(maxFiles);

        foreach (var file in files)
        {
            try
            {
                using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                joins.AddRange(RobloxActivityWatcher.ParseAllJoins(
                    reader.ReadToEnd(), file.FullName, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Log em uso exclusivo ou sem permissão: ignora.
            }
        }

        return joins
            .GroupBy(j => j.PlaceId)
            .Select(g => g.OrderByDescending(j => j.DetectedAtUtc).First())
            .OrderByDescending(j => j.DetectedAtUtc)
            .Take(MaxEntries)
            .ToList();
    }

    /// <summary>Semeia o histórico com os logs do Roblox e completa nome/criador/imagens que faltarem.</summary>
    public async Task<bool> ImportFromRobloxLogsAsync(string? logsDirectory = null, CancellationToken ct = default)
    {
        logsDirectory ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

        bool changed = false;
        foreach (var join in ScanRobloxLogs(logsDirectory))
        {
            changed |= Upsert(new RecentGame
            {
                PlaceId = join.PlaceId,
                Name = $"Place {join.PlaceId}",
                LastJobId = join.JobId,
                LastJoinedUtc = join.DetectedAtUtc
            });
        }

        foreach (var game in Items.Where(g => !g.HasMetadata || string.IsNullOrWhiteSpace(g.ThumbnailUrl)))
        {
            var meta = await RobloxActivityWatcher.ResolveGameMetadataAsync(game.PlaceId, ct);
            if (meta is not null)
            {
                changed |= Upsert(FromMetadata(game.PlaceId, meta, game.LastJoinedUtc, game.LastJobId));
            }
        }

        if (changed)
        {
            Save();
        }

        return changed;
    }

    public static RecentGame FromMetadata(string placeId, GameMetadata meta, DateTimeOffset joinedUtc, string? jobId) => new()
    {
        PlaceId = placeId,
        UniverseId = meta.UniverseId,
        Name = meta.Name,
        Creator = meta.Creator,
        IconUrl = meta.IconUrl,
        ThumbnailUrl = meta.ThumbnailUrl,
        LastJobId = jobId,
        LastJoinedUtc = joinedUtc
    };

    private static bool Merge(RecentGame target, RecentGame source)
    {
        bool changed = false;
        if (!string.IsNullOrWhiteSpace(source.UniverseId) && source.UniverseId != target.UniverseId)
        {
            target.UniverseId = source.UniverseId;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(source.Name) && !source.Name.StartsWith("Place ", StringComparison.Ordinal) && source.Name != target.Name)
        {
            target.Name = source.Name;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(source.Creator) && source.Creator != target.Creator)
        {
            target.Creator = source.Creator;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(source.IconUrl) && source.IconUrl != target.IconUrl)
        {
            target.IconUrl = source.IconUrl;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(source.ThumbnailUrl) && source.ThumbnailUrl != target.ThumbnailUrl)
        {
            target.ThumbnailUrl = source.ThumbnailUrl;
            changed = true;
        }

        return changed;
    }

    private static List<RecentGame> Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return (JsonSerializer.Deserialize<List<RecentGame>>(File.ReadAllText(path)) ?? new List<RecentGame>())
                    .Where(g => long.TryParse(g.PlaceId, out _))
                    .OrderByDescending(g => g.LastJoinedUtc)
                    .Take(MaxEntries)
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return new List<RecentGame>();
    }
}
