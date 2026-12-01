using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using PilotStrap.Core.Configuration;

namespace PilotStrap.Core.Deployment;

public sealed class RobloxDeploymentClient : IDisposable
{
    private const string VersionEndpoint = "https://clientsettings.roblox.com/v2/client-version/WindowsPlayer";
    private const string CdnBase = "https://setup.rbxcdn.com/";
    public const string CompletionMarkerFileName = ".pilotstrap-complete";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public async Task<string> GetLatestVersionHashAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(VersionEndpoint, ct);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("clientVersionUpload").GetString()
               ?? throw new InvalidOperationException("Resposta inválida da API de versão do Roblox.");
    }

    public static bool IsVersionComplete(IsolatedEnvironment env, string versionHash)
    {
        var versionDir = env.GetVersionDirectory(versionHash);
        return File.Exists(Path.Combine(versionDir, "RobloxPlayerBeta.exe"))
               && File.Exists(Path.Combine(versionDir, "AppSettings.xml"))
               && File.Exists(Path.Combine(versionDir, CompletionMarkerFileName));
    }

    public async Task<string> EnsureVersionInstalledAsync(
        IsolatedEnvironment env,
        string versionHash,
        IProgress<(string Status, double Progress)>? progress = null,
        CancellationToken ct = default)
    {
        var versionDir = env.GetVersionDirectory(versionHash);
        var exePath = Path.Combine(versionDir, "RobloxPlayerBeta.exe");
        var markerPath = Path.Combine(versionDir, CompletionMarkerFileName);

        if (IsVersionComplete(env, versionHash))
        {
            progress?.Report(("Cliente Roblox verificado e pronto (100%).", 1.0));
            return exePath;
        }

        Directory.CreateDirectory(versionDir);
        progress?.Report(("Consultando manifesto de pacotes do Roblox...", 0.05));

        var manifestUrl = $"{CdnBase}{versionHash}-rbxPkgManifest.txt";
        var manifestText = await _http.GetStringAsync(manifestUrl, ct);
        var entries = PackageManifest.Parse(manifestText)
            .Where(e => PackageDirectoryMap.ResolveRelativeDirectory(e.FileName) is not null)
            .ToList();

        int completed = 0;
        using var downloadGate = new SemaphoreSlim(6);
        using var extractLock = new SemaphoreSlim(1, 1);

        var tasks = entries.Select(async entry =>
        {
            await downloadGate.WaitAsync(ct);
            try
            {
                var cacheZip = Path.Combine(env.DownloadsDirectory, $"{versionHash}-{entry.FileName}");
                if (!File.Exists(cacheZip))
                {
                    await DownloadPackageAsync(versionHash, entry.FileName, cacheZip, ct);
                }

                try
                {
                    await VerifyMd5Async(cacheZip, entry.Md5Hash, ct);
                }
                catch (InvalidDataException)
                {
                    File.Delete(cacheZip);
                    await DownloadPackageAsync(versionHash, entry.FileName, cacheZip, ct);
                    await VerifyMd5Async(cacheZip, entry.Md5Hash, ct);
                }

                var relDir = PackageDirectoryMap.ResolveRelativeDirectory(entry.FileName) ?? string.Empty;
                var targetDir = string.IsNullOrEmpty(relDir) ? versionDir : Path.Combine(versionDir, relDir);

                await extractLock.WaitAsync(ct);
                try
                {
                    SafeZipExtractor.ExtractToDirectory(cacheZip, targetDir);
                }
                finally
                {
                    extractLock.Release();
                }

                var done = Interlocked.Increment(ref completed);
                var ratio = 0.08 + (0.88 * done / Math.Max(1, entries.Count));
                progress?.Report(($"Baixado e extraído {entry.FileName} ({done}/{entries.Count})", ratio));
            }
            finally
            {
                downloadGate.Release();
            }
        });

        await Task.WhenAll(tasks);

        var appSettingsXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <Settings>
                <ContentFolder>content</ContentFolder>
                <BaseUrl>http://www.roblox.com</BaseUrl>
            </Settings>
            """;
        await File.WriteAllTextAsync(Path.Combine(versionDir, "AppSettings.xml"), appSettingsXml, ct);
        await File.WriteAllTextAsync(markerPath, $"{versionHash}|{DateTimeOffset.UtcNow:O}", ct);

        progress?.Report(("Cliente Roblox verificado e pronto (100%).", 1.0));
        return exePath;
    }

    private async Task DownloadPackageAsync(string versionHash, string fileName, string destinationZip, CancellationToken ct)
    {
        var pkgUrl = $"{CdnBase}{versionHash}-{fileName}";
        await using var stream = await _http.GetStreamAsync(pkgUrl, ct);
        await using var file = File.Create(destinationZip);
        await stream.CopyToAsync(file, ct);
    }

    private static async Task VerifyMd5Async(string filePath, string expectedMd5, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedMd5))
        {
            return;
        }

        await using var stream = File.OpenRead(filePath);
        var hash = await MD5.HashDataAsync(stream, ct);
        var actual = Convert.ToHexString(hash);
        if (!string.Equals(actual, expectedMd5, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Falha de integridade MD5 no pacote {Path.GetFileName(filePath)}.");
        }
    }

    public void Dispose() => _http.Dispose();
}
