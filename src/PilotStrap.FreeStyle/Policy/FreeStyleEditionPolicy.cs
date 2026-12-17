using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.FreeStyle.Graphics;
using PilotStrap.FreeStyle.Performance;

namespace PilotStrap.FreeStyle.Policy;

public sealed class FreeStyleEditionPolicy : IEditionPolicy
{
    public EditionKind Edition => EditionKind.FreeStyle;
    public string EditionDisplayName => "PilotStrap FreeStyle (dead pilot)";
    public string IsolatedFolderName => "PilotStrapFreeStyle";
    private const int FpsCap = 1000;
    public int MaxAllowedFps => FpsCap;
    public bool IsStrictLeagueMode => false;

    public SanitizationReport SanitizeAndPersist(
        IsolatedEnvironment environment,
        LauncherConfig config,
        IDictionary<string, string>? requestedFlags = null)
    {
        environment.EnsureDirectories();

        var report = new SanitizationReport
        {
            EditionName = EditionDisplayName,
            TimestampUtc = DateTimeOffset.UtcNow,
            IsolatedRootPath = environment.RootDirectory,
            StagingJsonPath = environment.StagingClientAppSettingsPath,
            ExecutableSha256 = IntegrityHashAuditor.ComputeCurrentExecutableSha256()
        };

        var merged = BuildFlags(environment, config, config.UserCustomFlags.Concat(requestedFlags ?? new Dictionary<string, string>()), report.RemovedBlacklistedFlags, out var targetFps);

        var finalJson = ClientAppSettingsManager.WriteFlagsToAllTargets(environment, merged);
        report.EffectiveTargetFps = targetFps;
        report.EffectiveFrameBufferSize = merged.TryGetValue("DFIntMaxFrameBufferSize", out var fb) ? fb : "Default";
        report.EffectiveMtuSize = merged.TryGetValue("DFIntConnectionMTUSize", out var mtu) ? mtu : "1492";
        report.ClientAppSettingsSha256 = IntegrityHashAuditor.ComputeSha256FromText(finalJson);
        report.SynchronizedVersionJsonPaths.AddRange(environment.EnumerateAllClientAppSettingsTargets());

        var reportJson = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(environment.AuditReportPath, reportJson);

        return report;
    }

    /// <summary>Visual escolhido + as flags dadas (só as que o Roblox aceita) + o limite de FPS.</summary>
    public static Dictionary<string, string> BuildFlags(IsolatedEnvironment environment, LauncherConfig config,
        IEnumerable<KeyValuePair<string, string>> userFlags, ICollection<string> removed, out int targetFps)
    {
        // Visual do FreeStyle: só FastFlags que o Roblox ainda aceita (allowlist publicada pelo Roblox, salva pelo
        // LiveFlagAllowlist; sem cópia salva, a lista fixa). O resto seria ignorado pelo jogo.
        var allowed = new LiveFlagAllowlist(environment).Current().Flags;
        var visual = FreeStyleVisualProfiles.Load(environment, config.SelectedPreset);
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in FreeStyleVisualProfiles.GetFlags(visual.Preset))
        {
            if (allowed.Contains(kv.Key))
            {
                merged[kv.Key] = kv.Value;
            }
            else
            {
                removed.Add($"{kv.Key} (do visual; saiu da lista do Roblox)");
            }
        }

        foreach (var kv in userFlags)
        {
            if (allowed.Contains(kv.Key))
            {
                merged[kv.Key] = kv.Value;
            }
            else
            {
                removed.Add($"{kv.Key} (ignorada pelo Roblox)");
            }
        }

        // Mesmo número no FastFlag e no limite do menu do Roblox (FramerateCap): dois limites diferentes
        // fazem o FPS oscilar. 9999 = "sem limite" nos dois.
        targetFps = config.TargetFps switch
        {
            FpsPlanner.UnlimitedCap => FpsPlanner.UnlimitedCap,
            <= 0 => FpsPlanner.FallbackRefreshRate,
            _ => Math.Clamp(config.TargetFps, FpsPlanner.MinFps, FpsCap)
        };
        merged["DFIntTaskSchedulerTargetFps"] = targetFps.ToString();
        return merged;
    }
}
