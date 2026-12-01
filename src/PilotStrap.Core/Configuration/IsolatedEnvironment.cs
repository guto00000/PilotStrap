using System.IO;

namespace PilotStrap.Core.Configuration;

public sealed class IsolatedEnvironment
{
    public string EditionFolderName { get; }
    public string RootDirectory { get; }
    public string ConfigDirectory { get; }
    public string ConfigFilePath { get; }
    public string ClientSettingsDirectory { get; }
    public string StagingClientAppSettingsPath { get; }
    public string VersionsDirectory { get; }
    public string DownloadsDirectory { get; }
    public string LogsDirectory { get; }
    public string AuditReportPath { get; }
    public string ModificationsDirectory { get; }

    public IsolatedEnvironment(string editionFolderName, string? baseLocalAppDataOverride = null)
    {
        if (string.IsNullOrWhiteSpace(editionFolderName))
        {
            throw new ArgumentException("Edition folder name cannot be empty.", nameof(editionFolderName));
        }

        EditionFolderName = editionFolderName;
        var baseDir = string.IsNullOrWhiteSpace(baseLocalAppDataOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : baseLocalAppDataOverride;

        RootDirectory = Path.Combine(baseDir, editionFolderName);
        ConfigDirectory = Path.Combine(RootDirectory, "Config");
        ConfigFilePath = Path.Combine(ConfigDirectory, "launcher.json");
        ClientSettingsDirectory = Path.Combine(RootDirectory, "ClientSettings");
        StagingClientAppSettingsPath = Path.Combine(ClientSettingsDirectory, "ClientAppSettings.json");
        VersionsDirectory = Path.Combine(RootDirectory, "Versions");
        DownloadsDirectory = Path.Combine(RootDirectory, "Downloads");
        LogsDirectory = Path.Combine(RootDirectory, "Logs");
        AuditReportPath = Path.Combine(LogsDirectory, "AuditReport.json");
        ModificationsDirectory = Path.Combine(RootDirectory, "Modifications");

        EnsureDirectories();
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(ClientSettingsDirectory);
        Directory.CreateDirectory(VersionsDirectory);
        Directory.CreateDirectory(DownloadsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ModificationsDirectory);
    }

    public string GetVersionDirectory(string versionHash) => Path.Combine(VersionsDirectory, versionHash);

    public string GetVersionClientAppSettingsPath(string versionHash) =>
        Path.Combine(GetVersionDirectory(versionHash), "ClientSettings", "ClientAppSettings.json");

    public IReadOnlyList<string> EnumerateAllClientAppSettingsTargets()
    {
        var targets = new List<string> { StagingClientAppSettingsPath };
        if (Directory.Exists(VersionsDirectory))
        {
            foreach (var dir in Directory.GetDirectories(VersionsDirectory))
            {
                targets.Add(Path.Combine(dir, "ClientSettings", "ClientAppSettings.json"));
            }
        }
        return targets;
    }
}
