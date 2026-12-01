using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PilotStrap.Core.Telemetry;

public static class IntegrityHashAuditor
{
    public static string ComputeSha256FromText(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static string ComputeCurrentExecutableSha256()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(processPath) || !File.Exists(processPath))
            {
                return "UNAVAILABLE";
            }

            using var stream = File.OpenRead(processPath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch
        {
            return "UNAVAILABLE";
        }
    }
}
