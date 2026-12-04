namespace PilotStrap.Core.Models;

public sealed record ServerSessionInfo(
    string PlaceId,
    string JobId,
    string ServerIp,
    string LogFilePath,
    DateTimeOffset DetectedAtUtc,
    string? UniverseId = null,
    string? GameName = null,
    string? GameIconUrl = null,
    string? CreatorName = null,
    string? ServerLocation = null);
