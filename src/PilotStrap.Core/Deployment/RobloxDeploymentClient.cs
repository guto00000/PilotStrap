using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using PilotStrap.Core.Configuration;

namespace PilotStrap.Core.Deployment;

public sealed class RobloxDeploymentClient : IDisposable
{
    private const string VersionEndpoint = "https://clientsettings.roblox.com/v2/client-version/WindowsPlayer";
    private const string CdnBase = "https://setup.rbxcdn.com/";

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

    public async Task<string> EnsureVersionInstalledAsync(
        IsolatedEnvironment env,
        string versionHash,
        IProgress<(string Status, double Progress)>? progress = null,
        CancellationToken ct = default)
    {
        var versionDir = env.GetVersionDirectory(versionHash);
        var exePath = Path.Combine(versionDir, "RobloxPlayerBeta.exe");
        if (File.Exists(exePath))
        {
            progress?.Report(("Cliente Roblox já atualizado nesta edição.", 1.0));
            return exePath;
        }

        Directory.CreateDirectory(versionDir);
        progress?.Report(("Consultando manifesto de pacotes...", 0.05));

        var manifestUrl = $"{CdnBase}{versionHash}-rbxPkgManifest.txt";
        var manifestText = await _http.GetStringAsync(manifestUrl, ct);
        var entries = PackageManifest.Parse(manifestText)
            .Where(e => PackageDirectoryMap.ResolveRelativeDirectory(e.FileName) is not null)
            .ToList();

        int completed = 0;
        using var gate = new SemaphoreSlim(6);
        var tasks = entries.Select(async entry =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var cacheZip = Path.Combine(env.DownloadsDirectory, $"{versionHash}-{entry.FileName}");
                if (!File.Exists(cacheZip))
                {
                    var pkgUrl = $"{CdnBase}{versionHash}-{entry.FileName}";
                    await using var stream = await _http.GetStreamAsync(pkgUrl, ct);
                    await using var file = File.Create(cacheZip);
                    await stream.CopyToAsync(file, ct);
                }

                await VerifyMd5Async(cacheZip, entry.Md5Hash, ct);

                var relDir = PackageDirectoryMap.ResolveRelativeDirectory(entry.FileName) ?? string.Empty;
                var targetDir = string.IsNullOrEmpty(relDir) ? versionDir : Path.Combine(versionDir, relDir);
                Directory.CreateDirectory(targetDir);
                ZipFile.ExtractToDirectory(cacheZip, targetDir, overwriteFiles: true);

                var done = Interlocked.Increment(ref completed);
                progress?.Report(($"Extraindo {entry.FileName} ({done}/{entries.Count})", (double)done / entries.Count));
            }
            finally
            {
                gate.Release();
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

        return exePath;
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
