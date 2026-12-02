using PilotStrap.Core.Models;

namespace PilotStrap.FreeStyle.Play;

/// <summary>
/// "Voltar ao último servidor": usa o JobId que o histórico já guarda (lido dos logs do Roblox) para reentrar
/// no mesmo servidor. Só aceita PlaceId numérico e JobId no formato GUID, então nada estranho vai parar na
/// linha de comando do Roblox.
/// </summary>
public static class RejoinPlanner
{
    /// <summary>Deep link do cliente do Roblox para um servidor específico, ou null se os dados não forem válidos.</summary>
    public static string? BuildRejoinUri(string? placeId, string? jobId) =>
        PilotStrap.Core.UI.RecentGameCard.BuildRejoinUri(placeId, jobId);

    /// <summary>O jogo mais recente do histórico que tem um servidor válido para voltar.</summary>
    public static RecentGame? PickLastServer(IEnumerable<RecentGame> history) =>
        history.Where(g => BuildRejoinUri(g.PlaceId, g.LastJobId) is not null)
               .OrderByDescending(g => g.LastJoinedUtc)
               .FirstOrDefault();
}
