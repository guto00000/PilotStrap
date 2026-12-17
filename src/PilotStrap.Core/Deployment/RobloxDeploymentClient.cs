using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using PilotStrap.Core.Configuration;

namespace PilotStrap.Core.Deployment;

/// <summary>
/// Baixa e instala o cliente oficial do Roblox (pacotes do CDN da própria Roblox, conferidos por MD5).
/// Resistente a rede ruim: consulta a versão no endpoint com CDN e cai no normal; escolhe o espelho do CDN que
/// responder primeiro; tenta cada pacote de novo (com espera crescente e trocando de espelho) e corta downloads
/// travados em vez de ficar esperando para sempre.
/// </summary>
public sealed class RobloxDeploymentClient : IDisposable
{
    public static IReadOnlyList<string> VersionEndpoints => RobloxBinary.Player.VersionEndpoints;

    /// <summary>Espelhos oficiais do CDN de instalação do Roblox (o primeiro é o padrão).</summary>
    public static readonly IReadOnlyList<string> DefaultCdnMirrors = new[]
    {
        "https://setup.rbxcdn.com/",
        "https://setup-aws.rbxcdn.com/",
        "https://setup-ak.rbxcdn.com/",
        "https://s3.amazonaws.com/setup.roblox.com/"
    };

    public const string CompletionMarkerFileName = ".pilotstrap-complete";
    public const int MaxPackageAttempts = 4;

    private readonly HttpClient _http;
    private readonly RobloxBinary _binary;
    private string ReadyText => ReferenceEquals(_binary, RobloxBinary.Studio) ? "Roblox Studio verificado e pronto (100%)." : "Cliente Roblox verificado e pronto (100%).";
    private readonly IReadOnlyList<string> _mirrors;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _stallTimeout;
    private readonly TimeSpan _probeTimeout;
    private string? _preferredMirror;

    public RobloxDeploymentClient()
        : this(new HttpClientHandler(), null)
    {
    }

    /// <summary>Instala outro programa do Roblox (ex.: <see cref="RobloxBinary.Studio"/>).</summary>
    public RobloxDeploymentClient(RobloxBinary binary)
        : this(new HttpClientHandler(), null, binary: binary)
    {
    }

    /// <param name="handler">Handler HTTP (os testes passam um servidor falso).</param>
    /// <param name="mirrors">Espelhos do CDN; null = <see cref="DefaultCdnMirrors"/>.</param>
    /// <param name="retryDelay">Espera base entre tentativas (dobra a cada falha).</param>
    /// <param name="stallTimeout">Sem receber nenhum byte por esse tempo, o download é cortado e tentado de novo.</param>
    /// <param name="binary">Programa a instalar; null = Player (o jogo).</param>
    public RobloxDeploymentClient(HttpMessageHandler handler, IReadOnlyList<string>? mirrors, TimeSpan? retryDelay = null, TimeSpan? stallTimeout = null, RobloxBinary? binary = null)
    {
        _binary = binary ?? RobloxBinary.Player;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PilotStrap/1.0");
        _mirrors = mirrors is { Count: > 0 } ? mirrors : DefaultCdnMirrors;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        _stallTimeout = stallTimeout ?? TimeSpan.FromSeconds(30);
        _probeTimeout = TimeSpan.FromSeconds(5);
    }

    /// <summary>Espelho em uso (depois da primeira consulta).</summary>
    public string? PreferredMirror => _preferredMirror;

    public async Task<string> GetLatestVersionHashAsync(CancellationToken ct = default)
    {
        Exception? last = null;
        foreach (var endpoint in _binary.VersionEndpoints)
        {
            try
            {
                using var response = await _http.GetAsync(endpoint, ct);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var hash = doc.RootElement.GetProperty("clientVersionUpload").GetString();
                if (!string.IsNullOrWhiteSpace(hash) && hash.StartsWith("version-", StringComparison.Ordinal))
                {
                    return hash;
                }

                last = new InvalidOperationException("Resposta inválida da API de versão do Roblox.");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
            {
                last = ex;
            }
        }

        throw new InvalidOperationException("Não foi possível consultar a versão do Roblox (sem conexão com a Roblox?).", last);
    }

    public static bool IsVersionComplete(IsolatedEnvironment env, string versionHash, RobloxBinary? binary = null)
    {
        var versionDir = env.GetVersionDirectory(versionHash);
        return File.Exists(Path.Combine(versionDir, (binary ?? RobloxBinary.Player).ExecutableName))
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
        var exePath = Path.Combine(versionDir, _binary.ExecutableName);
        var markerPath = Path.Combine(versionDir, CompletionMarkerFileName);

        if (IsVersionComplete(env, versionHash, _binary))
        {
            progress?.Report((ReadyText, 1.0));
            return exePath;
        }

        Directory.CreateDirectory(versionDir);
        Directory.CreateDirectory(env.DownloadsDirectory);
        progress?.Report(("Consultando manifesto de pacotes do Roblox...", 0.05));

        var manifestText = await GetStringWithFallbackAsync($"{versionHash}-rbxPkgManifest.txt", ct);
        var entries = PackageManifest.Parse(manifestText)
            .Where(e => PackageDirectoryMap.ResolveRelativeDirectory(e.FileName, _binary.PackageMap) is not null)
            .ToList();
        if (entries.Count == 0)
        {
            throw new InvalidDataException("Manifesto de pacotes do Roblox vazio ou inválido.");
        }

        int completed = 0;
        var meter = new DownloadMeter(entries.Sum(e => e.PackedSize));
        double Ratio(int done) => 0.08 + 0.88 * (meter.TotalBytes > 0 ? meter.Fraction : (double)done / entries.Count);
        void ReportBytes()
        {
            if (progress is not null && meter.ShouldReport())
            {
                progress.Report((meter.Describe(), Ratio(Volatile.Read(ref completed))));
            }
        }

        using var downloadGate = new SemaphoreSlim(6);
        using var extractLock = new SemaphoreSlim(1, 1);

        var tasks = entries.Select(async entry =>
        {
            await downloadGate.WaitAsync(ct);
            try
            {
                var cacheZip = Path.Combine(env.DownloadsDirectory, $"{versionHash}-{entry.FileName}");
                await EnsurePackageAsync(versionHash, entry, cacheZip, meter, ReportBytes, ct);

                var relDir = PackageDirectoryMap.ResolveRelativeDirectory(entry.FileName, _binary.PackageMap) ?? string.Empty;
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
                progress?.Report(($"{meter.Describe()} ({done}/{entries.Count} pacotes)", Ratio(done)));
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

        // Versão instalada e marcada: os zips já não servem para nada (eram ~230 MB guardados à toa).
        CleanupStaleVersions(env, versionHash);
        DeleteDownloadedPackages(env, versionHash);

        progress?.Report((ReadyText, 1.0));
        return exePath;
    }

    /// <summary>Só baixa e confere os pacotes (um por vez); não extrai nem mexe na versão instalada.</summary>
    public async Task PredownloadAsync(IsolatedEnvironment env, string versionHash, CancellationToken ct = default)
    {
        if (!IsVersionComplete(env, versionHash, _binary))
        {
            Directory.CreateDirectory(env.DownloadsDirectory);
            DeletePackagesOfOtherVersions(env, versionHash);
            var entries = PackageManifest.Parse(await GetStringWithFallbackAsync($"{versionHash}-rbxPkgManifest.txt", ct))
                .Where(e => PackageDirectoryMap.ResolveRelativeDirectory(e.FileName, _binary.PackageMap) is not null);
            var meter = new DownloadMeter(0);
            foreach (var entry in entries)
            {
                await EnsurePackageAsync(versionHash, entry, Path.Combine(env.DownloadsDirectory, $"{versionHash}-{entry.FileName}"), meter, () => { }, ct);
            }
        }

        if (IsVersionComplete(env, versionHash, _binary))
        {
            DeleteDownloadedPackages(env, versionHash); // já instalada (talvez por outra janela, agora mesmo)
        }
    }

    /// <summary>Garante o pacote no cache, íntegro (MD5). Tenta até <see cref="MaxPackageAttempts"/> vezes, trocando de espelho.</summary>
    private async Task EnsurePackageAsync(
        string versionHash, PackageEntry entry, string cacheZip, DownloadMeter meter, Action onBytes, CancellationToken ct)
    {
        if (File.Exists(cacheZip))
        {
            if (await Md5MatchesAsync(cacheZip, entry.Md5Hash, ct))
            {
                meter.Add(entry.PackedSize); // já estava no cache
                return;
            }

            File.Delete(cacheZip);
        }

        var primary = await ResolveMirrorAsync(ct);
        var order = new[] { primary }.Concat(_mirrors.Where(m => m != primary)).ToList();
        Exception? last = null;

        for (int attempt = 0; attempt < MaxPackageAttempts; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(_retryDelay * Math.Pow(2, attempt - 1), ct);
                if (File.Exists(cacheZip) && await Md5MatchesAsync(cacheZip, entry.Md5Hash, ct))
                {
                    meter.Add(entry.PackedSize); // outra janela do PilotStrap terminou este pacote
                    return;
                }
            }

            var mirror = order[attempt % order.Count];
            long attemptBytes = 0;
            try
            {
                await DownloadAsync($"{mirror}{versionHash}-{entry.FileName}", cacheZip, entry.Md5Hash, n =>
                {
                    attemptBytes += n;
                    meter.Add(n);
                    onBytes();
                }, ct);
                meter.Add(entry.PackedSize - attemptBytes); // acerta pelo tamanho do manifesto
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (IsTransient(ex) || ex is InvalidDataException))
            {
                last = ex;
            }

            meter.Add(-attemptBytes); // tentativa perdida: a barra volta o que essa tentativa tinha somado
        }

        throw new IOException($"Não foi possível baixar {entry.FileName} depois de {MaxPackageAttempts} tentativas.", last);
    }

    /// <summary>Escolhe o espelho que responder primeiro (uma vez por instância). Sem resposta de nenhum, usa o padrão.</summary>
    private async Task<string> ResolveMirrorAsync(CancellationToken ct)
    {
        if (_preferredMirror is not null)
        {
            return _preferredMirror;
        }

        if (_mirrors.Count == 1)
        {
            return _preferredMirror = _mirrors[0];
        }

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        probeCts.CancelAfter(_probeTimeout);
        var probes = _mirrors.Select(async mirror =>
        {
            using var response = await _http.GetAsync($"{mirror}versionStudio", HttpCompletionOption.ResponseHeadersRead, probeCts.Token);
            response.EnsureSuccessStatusCode();
            return mirror;
        }).ToList();

        while (probes.Count > 0)
        {
            var finished = await Task.WhenAny(probes);
            probes.Remove(finished);
            if (finished.IsCompletedSuccessfully)
            {
                probeCts.Cancel();
                return _preferredMirror = finished.Result;
            }
        }

        ct.ThrowIfCancellationRequested();
        return _preferredMirror = _mirrors[0];
    }

    private async Task<string> GetStringWithFallbackAsync(string relativePath, CancellationToken ct)
    {
        var primary = await ResolveMirrorAsync(ct);
        Exception? last = null;
        foreach (var mirror in new[] { primary }.Concat(_mirrors.Where(m => m != primary)))
        {
            try
            {
                return await _http.GetStringAsync($"{mirror}{relativePath}", ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
            {
                last = ex;
            }
        }

        throw new IOException($"Não foi possível baixar {relativePath} de nenhum espelho do Roblox.", last);
    }

    private async Task DownloadAsync(string url, string destinationZip, string expectedMd5, Action<long> onBytes, CancellationToken ct)
    {
        var partPath = $"{destinationZip}.{Guid.NewGuid():N}.part"; // duas janelas podem baixar o mesmo pacote ao mesmo tempo
        try
        {
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(partPath);
                var buffer = new byte[81920];
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    stall.CancelAfter(_stallTimeout);
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(buffer, stall.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TimeoutException($"Download travado por mais de {_stallTimeout.TotalSeconds:0}s: {url}");
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    onBytes(read);
                }
            }

            if (!await Md5MatchesAsync(partPath, expectedMd5, ct))
            {
                throw new InvalidDataException($"Falha de integridade MD5 no pacote {Path.GetFileName(destinationZip)}.");
            }

            // Só vira ".zip" depois de completo e conferido: queda de rede ou outra janela do PilotStrap nunca deixa
            // um pacote ruim no cache com o nome final.
            try
            {
                File.Move(partPath, destinationZip, overwrite: true);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException($"Pacote em uso: {Path.GetFileName(destinationZip)}", ex);
            }
        }
        finally
        {
            if (File.Exists(partPath))
            {
                File.Delete(partPath);
            }
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or TimeoutException or IOException or JsonException
            or KeyNotFoundException or InvalidOperationException;

    /// <summary>
    /// Remove pacotes em cache e pastas de versões antigas do Roblox (mantém só a versão atual).
    /// Falhas (ex.: versão antiga ainda aberta) são ignoradas e tentadas de novo no próximo launch.
    /// </summary>
    public static void CleanupStaleVersions(IsolatedEnvironment env, string currentVersionHash)
    {
        DeletePackagesOfOtherVersions(env, currentVersionHash);

        if (Directory.Exists(env.VersionsDirectory))
        {
            foreach (var dir in Directory.GetDirectories(env.VersionsDirectory))
            {
                if (!string.Equals(Path.GetFileName(dir), currentVersionHash, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(() => Directory.Delete(dir, recursive: true));
                }
            }
        }
    }

    private static void DeletePackagesOfOtherVersions(IsolatedEnvironment env, string versionHash)
    {
        if (!Directory.Exists(env.DownloadsDirectory))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(env.DownloadsDirectory))
        {
            if (!Path.GetFileName(file).StartsWith(versionHash + "-", StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(() => File.Delete(file));
            }
        }
    }

    /// <summary>Apaga os zips da versão já instalada (só depois do marcador de conclusão).</summary>
    public static void DeleteDownloadedPackages(IsolatedEnvironment env, string versionHash)
    {
        if (!Directory.Exists(env.DownloadsDirectory))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(env.DownloadsDirectory, versionHash + "-*"))
        {
            TryDelete(() => File.Delete(file));
        }
    }

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static async Task<bool> Md5MatchesAsync(string filePath, string expectedMd5, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedMd5))
        {
            return true;
        }

        await using var stream = File.OpenRead(filePath);
        var hash = await MD5.HashDataAsync(stream, ct);
        return string.Equals(Convert.ToHexString(hash), expectedMd5, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => _http.Dispose();
}
