using System.IO;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;

namespace PilotStrap.Leagues.Security;

public sealed class LeaguesHardcodedPolicy : IEditionPolicy
{
    public const int MaxFpsCap = 240;
    public const string LockedFrameBufferSize = "10";
    public const string StandardMtuSize = "1492";

    public static readonly IReadOnlyList<string> BlacklistedFlagSubstrings = new[]
    {
        "Humanoid",
        "Worldstep",
        "Timestep",
        "Substep",
        "DataSender",
        "Replicator",
        "Collision",
        "Hipheight",
        "Velocity",
        "Altitude",
        "Freefall"
    };

    public EditionKind Edition => EditionKind.Leagues;
    public string EditionDisplayName => "PilotStrap Leagues (Mango Inc / Pilot Store)";
    public string IsolatedFolderName => "PilotStrapLeagues";
    public int MaxAllowedFps => MaxFpsCap;
    public bool IsStrictLeagueMode => true;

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

        // Lê qualquer ClientAppSettings.json já existente no staging para auditar e sanitizar
        // qualquer edição manual feita fora do launcher.
        var diskFlags = ClientAppSettingsManager.ReadRawFlags(environment.StagingClientAppSettingsPath, out bool wasCorrupted);
        if (wasCorrupted)
        {
            report.CorruptedJsonReset = true;
        }
        else
        {
            foreach (var kv in diskFlags)
            {
                merged[kv.Key] = kv.Value;
            }
        }

        if (requestedFlags is not null)
        {
            foreach (var kv in requestedFlags)
            {
                merged[kv.Key] = kv.Value;
            }
        }

        var desiredFps = Math.Clamp(config.TargetFps <= 0 ? MaxFpsCap : config.TargetFps, 30, MaxFpsCap);
        if (!merged.ContainsKey("DFIntTaskSchedulerTargetFps"))
        {
            merged["DFIntTaskSchedulerTargetFps"] = desiredFps.ToString();
        }

        var sanitized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in merged)
        {
            if (ContainsBlacklistedSubstring(kv.Key))
            {
                report.RemovedBlacklistedFlags.Add(kv.Key);
                continue;
            }

            if (kv.Key.Contains("MTUSize", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(kv.Value, out int mtu) || mtu != 1492)
                {
                    report.SanitizedValues.Add($"{kv.Key}: '{kv.Value}' -> '{StandardMtuSize}'");
                }

                if (string.Equals(kv.Key, "DFIntConnectionMTUSize", StringComparison.OrdinalIgnoreCase))
                {
                    sanitized["DFIntConnectionMTUSize"] = StandardMtuSize;
                }
                else
                {
                    report.RemovedBlacklistedFlags.Add(kv.Key);
                }
                continue;
            }

            if (string.Equals(kv.Key, "DFIntTaskSchedulerTargetFps", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(kv.Value, out int parsedFps) || parsedFps <= 0 || parsedFps > MaxFpsCap)
                {
                    report.SanitizedValues.Add($"DFIntTaskSchedulerTargetFps: '{kv.Value}' -> '{MaxFpsCap}'");
                    sanitized["DFIntTaskSchedulerTargetFps"] = MaxFpsCap.ToString();
                }
                else
                {
                    sanitized["DFIntTaskSchedulerTargetFps"] = parsedFps.ToString();
                }
                continue;
            }

            if (string.Equals(kv.Key, "DFIntMaxFrameBufferSize", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(kv.Value, LockedFrameBufferSize, StringComparison.Ordinal))
                {
                    report.SanitizedValues.Add($"DFIntMaxFrameBufferSize: '{kv.Value}' -> '{LockedFrameBufferSize}'");
                }
                sanitized["DFIntMaxFrameBufferSize"] = LockedFrameBufferSize;
                continue;
            }

            sanitized[kv.Key] = kv.Value;
        }

        // Garante presença obrigatória das travas hard-coded mesmo se removidas manualmente.
        if (!sanitized.ContainsKey("DFIntTaskSchedulerTargetFps"))
        {
            sanitized["DFIntTaskSchedulerTargetFps"] = desiredFps.ToString();
        }

        sanitized["DFIntMaxFrameBufferSize"] = LockedFrameBufferSize;
        sanitized["DFIntConnectionMTUSize"] = StandardMtuSize;

        var finalJson = ClientAppSettingsManager.WriteFlagsToAllTargets(environment, sanitized);

        // Zero ReShade / DLL proxy na Leagues: remove e registra no relatório (reprova o PassedAudit).
        report.RemovedForeignModules.AddRange(LeaguesClientIntegrityGuard.EnforceCleanVersions(environment));

        report.EffectiveTargetFps = int.Parse(sanitized["DFIntTaskSchedulerTargetFps"]);
        report.EffectiveFrameBufferSize = LockedFrameBufferSize;
        report.EffectiveMtuSize = StandardMtuSize;
        report.ClientAppSettingsSha256 = IntegrityHashAuditor.ComputeSha256FromText(finalJson);
        report.SynchronizedVersionJsonPaths.AddRange(environment.EnumerateAllClientAppSettingsTargets());

        var reportJson = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(environment.AuditReportPath, reportJson);

        return report;
    }

    public static bool ContainsBlacklistedSubstring(string flagName)
    {
        foreach (var blocked in BlacklistedFlagSubstrings)
        {
            if (flagName.Contains(blocked, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
