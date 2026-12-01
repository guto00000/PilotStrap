using System.IO;
using System.Text.RegularExpressions;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Telemetry;

public static partial class RobloxActivityWatcher
{
    [GeneratedRegex(@"place\s+(?<place>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceRegex();

    [GeneratedRegex(@"Joining game '(?<job>[0-9a-fA-F\-]{36})'", RegexOptions.IgnoreCase)]
    private static partial Regex JobRegex();

    [GeneratedRegex(@"UDMUX Address\s*=\s*(?<ip>[0-9\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ServerIpRegex();

    public static ServerSessionInfo? TryReadLatestSession()
    {
        var logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox",
            "logs");

        if (!Directory.Exists(logsDir))
        {
            return null;
        }

        var latestLog = new DirectoryInfo(logsDir)
            .GetFiles("*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();

        if (latestLog is null)
        {
            return null;
        }

        try
        {
            using var fs = new FileStream(latestLog.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var content = reader.ReadToEnd();

            var place = PlaceRegex().Match(content).Groups["place"].Value;
            var job = JobRegex().Match(content).Groups["job"].Value;
            var ip = ServerIpRegex().Match(content).Groups["ip"].Value;

            if (string.IsNullOrEmpty(place) && string.IsNullOrEmpty(ip))
            {
                return null;
            }

            return new ServerSessionInfo(
                string.IsNullOrEmpty(place) ? "Desconhecido" : place,
                string.IsNullOrEmpty(job) ? "N/A" : job,
                string.IsNullOrEmpty(ip) ? "N/A" : ip,
                latestLog.FullName,
                DateTimeOffset.UtcNow);
        }
        catch
        {
            return null;
        }
    }
}
