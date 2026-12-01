namespace PilotStrap.Core.Models;

public sealed record ServerSessionInfo(
    string PlaceId,
    string JobId,
    string ServerIp,
    string LogFilePath,
    DateTimeOffset DetectedAtUtc);
