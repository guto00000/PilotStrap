using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;

namespace PilotStrap.FreeStyle.Policy;

public sealed class FreeStyleEditionPolicy : IEditionPolicy
{
    public EditionKind Edition => EditionKind.FreeStyle;
    public string EditionDisplayName => "PilotStrap FreeStyle (Mango Inc / Pilot Store)";
    public string IsolatedFolderName => "PilotStrapFreeStyle";
    public int MaxAllowedFps => 1000;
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

        var merged = PresetProfiles.GetPresetFlags(config.SelectedPreset);

        foreach (var kv in config.UserCustomFlags)
        {
            merged[kv.Key] = kv.Value;
        }

        if (requestedFlags is not null)
        {
            foreach (var kv in requestedFlags)
            {
                merged[kv.Key] = kv.Value;
            }
        }

        int targetFps = config.TargetFps <= 0 ? 360 : Math.Clamp(config.TargetFps, 30, MaxAllowedFps);
        merged["DFIntTaskSchedulerTargetFps"] = targetFps.ToString();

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
}
