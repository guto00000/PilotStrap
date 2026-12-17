using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.Core.UI;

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
        _items = [];
        ReloadIfChanged();
    }

    /// <summary>Guarda também o tempo de cada um dos últimos 7 dias. Só o FreeStyle liga.</summary>
    public bool TracksWeek { get; init; }

    private DateTime _fileStampUtc;

    /// <summary>Outra janela do PilotStrap gravou: parte do que está no disco, senão o próximo Save desfaria a mudança dela.</summary>
    private void ReloadIfChanged()
    {
        var stamp = File.GetLastWriteTimeUtc(FilePath);
        if (stamp != _fileStampUtc && TryLoad(FilePath) is { } items)
        {
            _items = items;
            _fileStampUtc = stamp;
        }
    }

    public string FilePath { get; }

    public IReadOnlyList<RecentGame> Items
    {
        get
        {
            lock (_sync)
            {
                return Visible(_items);
            }
        }
    }

    /// <summary>Todos os jogos com tempo contado, inclusive os que já saíram da lista. O mais jogado vem primeiro.</summary>
    public IReadOnlyList<RecentGame> Played
    {
        get
        {
            lock (_sync)
            {
                return _items.Where(g => g.PlaySeconds > 0).OrderByDescending(g => g.PlaySeconds).ToList();
            }
        }
    }

    /// <summary>"Tempo jogado: 12 h 30 min (2 h 10 min nos últimos 7 dias) · Mais jogados: A (9 h 00 min), B (3 h 30 min)"; vazio com menos de 1 minuto.</summary>
    public static string DescribePlayTime(IReadOnlyList<RecentGame> played, DateOnly? today = null)
    {
        var days = LastWeek(today);
        var week = played.Sum(g => g.DaySeconds.Where(d => days.Contains(d.Key)).Sum(d => d.Value));
        var total = played.Sum(g => g.PlaySeconds);
        var top = played.Where(g => g.PlaySeconds >= 60).Take(3)
            .Select(g => $"{(string.IsNullOrWhiteSpace(g.Name) ? $"Place {g.PlaceId}" : g.Name)} ({RecentGameCard.FormatPlayTime(g.PlaySeconds)})");
        return total < 60 ? "" : $"Tempo jogado: {RecentGameCard.FormatPlayTime(total)}{(week < 60 ? "" : $" ({RecentGameCard.FormatPlayTime(week)} nos últimos 7 dias)")} · Mais jogados: {string.Join(", ", top)}";
    }

    private static HashSet<string> LastWeek(DateOnly? today)
    {
        var last = today ?? DateOnly.FromDateTime(DateTime.Now);
        return Enumerable.Range(0, 7).Select(n => DayKey(last.AddDays(-n))).ToHashSet();
    }

    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Zera o tempo jogado de todos os jogos e grava. Se não der para gravar, nada muda e a exceção sai.</summary>
    public void ClearPlayTime()
    {
        lock (_sync)
        {
            ReloadIfChanged();
            var oldItems = _items;
            var old = _items.Select(g => (Game: g, g.PlaySeconds, g.DaySeconds)).ToList();
            foreach (var game in _items)
            {
                (game.PlaySeconds, game.DaySeconds) = (0, new());
            }

            _items = Prune(_items);
            try
            {
                Save();
            }
            catch
            {
                _items = oldItems;
                foreach (var (game, seconds, days) in old)
                {
                    (game.PlaySeconds, game.DaySeconds) = (seconds, days);
                }

                throw;
            }
        }
    }

    public void SetFavorite(string placeId, bool favorite)
    {
        lock (_sync)
        {
            ReloadIfChanged();
            if (_items.FirstOrDefault(g => g.PlaceId == placeId) is { } game)
            {
                game.IsFavorite = favorite;
            }
        }
    }

    /// <summary>Favoritos e os 12 mais recentes, por data.</summary>
    private static List<RecentGame> Visible(IEnumerable<RecentGame> items)
    {
        var ordered = items.OrderByDescending(g => g.LastJoinedUtc).ToList();
        var recent = ordered.Where(g => !g.IsFavorite).Take(MaxEntries).ToHashSet();
        return ordered.Where(g => g.IsFavorite || recent.Contains(g)).ToList();
    }

    /// <summary>Quem sai da lista só é apagado se não tiver tempo jogado.</summary>
    private static List<RecentGame> Prune(IEnumerable<RecentGame> items)
    {
        var all = items.ToList();
        var visible = Visible(all).ToHashSet();
        return all.Where(g => g.PlaySeconds > 0 || visible.Contains(g)).ToList();
    }

    /// <summary>Soma tempo jogado a um jogo do histórico. Retorna false se o jogo não está na lista.</summary>
    public bool AddPlayTime(string placeId, TimeSpan played, DateOnly? today = null)
    {
        if (played <= TimeSpan.Zero)
        {
            return false;
        }

        lock (_sync)
        {
            ReloadIfChanged();
            if (_items.FirstOrDefault(g => g.PlaceId == placeId) is not { } game)
            {
                return false;
            }

            var seconds = (long)played.TotalSeconds;
            game.PlaySeconds += seconds;
            if (!TracksWeek)
            {
                return true;
            }

            // Dicionário novo: a tela pode estar lendo o antigo.
            var keep = LastWeek(today);
            var days = game.DaySeconds.Where(d => keep.Contains(d.Key)).ToDictionary(d => d.Key, d => d.Value);
            var key = DayKey(today ?? DateOnly.FromDateTime(DateTime.Now));
            days[key] = days.GetValueOrDefault(key) + seconds;
            game.DaySeconds = days;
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
            ReloadIfChanged();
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

            _items = Prune(_items);
            return true;
        }
    }

    private bool _savingPaused;

    /// <summary>Ligado enquanto um backup é restaurado: uma busca que ainda roda não pode gravar o histórico antigo por cima.</summary>
    public void PauseSaving(bool paused)
    {
        lock (_sync)
        {
            _savingPaused = paused;
        }
    }

    public void Save()
    {
        lock (_sync)
        {
            if (_savingPaused)
            {
                return;
            }

            var json = JsonSerializer.Serialize(_items, JsonOptions);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = $"{FilePath}.{Guid.NewGuid():N}.part";
            try
            {
                File.WriteAllText(tmp, json);
                File.Move(tmp, FilePath, overwrite: true);
            }
            finally
            {
                File.Delete(tmp);
            }

            _fileStampUtc = File.GetLastWriteTimeUtc(FilePath);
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

    /// <summary>Null se o arquivo não existe, está preso ou quebrado.</summary>
    private static List<RecentGame>? TryLoad(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return Prune((JsonSerializer.Deserialize<List<RecentGame>>(File.ReadAllText(path)) ?? new List<RecentGame>())
                    .Where(g => long.TryParse(g.PlaceId, out _)));
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }
}
