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

    public bool HasMetadata => !string.IsNullOrWhiteSpace(UniverseId);
}
