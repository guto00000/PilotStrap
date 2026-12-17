namespace PilotStrap.Core.Models;

/// <summary>Um jogo do "Continuar jogando" (histórico local, por edição).</summary>
public sealed class RecentGame
{
    public string PlaceId { get; set; } = string.Empty;
    public string? UniverseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Creator { get; set; }
    public string? IconUrl { get; set; }
    public string? ThumbnailUrl { get; set; }
    public string? LastJobId { get; set; }
    public DateTimeOffset LastJoinedUtc { get; set; }

    /// <summary>Tempo total jogado neste jogo, medido pelo PilotStrap enquanto estava aberto.</summary>
    public long PlaySeconds { get; set; }

    private Dictionary<string, long> _daySeconds = new();

    /// <summary>Segundos jogados em cada um dos últimos 7 dias ("2026-12-17").</summary>
    public Dictionary<string, long> DaySeconds
    {
        get => _daySeconds;
        set => _daySeconds = value ?? new();
    }

    /// <summary>Fixado pelo jogador: aparece primeiro e não sai da lista quando ela enche.</summary>
    public bool IsFavorite { get; set; }

    public bool HasMetadata => !string.IsNullOrWhiteSpace(UniverseId);
}
