namespace PilotStrap.Core.Models;

public sealed class SanitizationReport
{
    public string EditionName { get; set; } = string.Empty;
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public string IsolatedRootPath { get; set; } = string.Empty;
    public string StagingJsonPath { get; set; } = string.Empty;
    public List<string> SynchronizedVersionJsonPaths { get; set; } = new();
    public bool CorruptedJsonReset { get; set; }
    public List<string> RemovedBlacklistedFlags { get; set; } = new();
    public List<string> SanitizedValues { get; set; } = new();
    public string ExecutableSha256 { get; set; } = string.Empty;
    public string ClientAppSettingsSha256 { get; set; } = string.Empty;
    public int EffectiveTargetFps { get; set; }
    public string EffectiveFrameBufferSize { get; set; } = string.Empty;
    public string EffectiveMtuSize { get; set; } = string.Empty;

    /// <summary>DLLs proxy / injetores de pós-processamento encontrados e removidos das pastas de versão.</summary>
    public List<string> RemovedForeignModules { get; set; } = new();

    public bool PassedAudit => RemovedBlacklistedFlags.Count == 0
                               && SanitizedValues.Count == 0
                               && RemovedForeignModules.Count == 0
                               && !CorruptedJsonReset;
}
