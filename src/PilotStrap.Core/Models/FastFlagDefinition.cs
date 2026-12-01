namespace PilotStrap.Core.Models;

public enum FastFlagCategory
{
    PerformanceFps,
    GraphicsCinema,
    NetworkStability,
    Interface
}

public sealed record FastFlagDefinition(
    string Name,
    FastFlagCategory Category,
    string ValueType,
    string DefaultValue,
    string DescriptionPtBr,
    bool AllowedInLeagues,
    bool FreeStyleOnly = false);
