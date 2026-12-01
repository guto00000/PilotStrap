using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;

namespace PilotStrap.FreeStyle.ReShade;

/// <summary>Estado persistido do ReShade (fica só em %localappdata%\PilotStrapFreeStyle\ReShade).</summary>
public sealed class ReShadeSettings
{
    public bool Enabled { get; set; }
    public string PresetFileName { get; set; } = ReShadeManager.DefaultPresetFileName;
    public string? InstalledVersion { get; set; }
    public string? DllSha256 { get; set; }
    public DateTimeOffset? DownloadedAtUtc { get; set; }
}

public sealed record ReShadeStatus(bool DllReady, bool ShadersReady, string? Version, string? DllSha256, int ShaderCount, int PresetCount);

/// <summary>
/// Integração do ReShade — EXCLUSIVA da edição FreeStyle (esta classe nem é compilada no
/// PilotStrap-Leagues.exe). Baixa o instalador oficial de reshade.me, extrai o ReShade64.dll,
/// baixa os shaders padrão (crosire/reshade-shaders, branch slim) e instala como dxgi.dll apenas
/// dentro de %localappdata%\PilotStrapFreeStyle\Versions\&lt;versão&gt;. Nada é injetado em processo:
/// é o próprio cliente que carrega o dxgi.dll da sua pasta, e remover o arquivo desfaz tudo.
/// </summary>
public sealed partial class ReShadeManager : IDisposable
{
    public const string PinnedVersion = "6.4.1";
    public const string HomePageUrl = "https://reshade.me/";
    public const string SetupUrlFormat = "https://reshade.me/downloads/ReShade_Setup_{0}.exe";
    public const string ShadersZipUrl = "https://github.com/crosire/reshade-shaders/archive/refs/heads/slim.zip";

    public const string ProxyDllName = "dxgi.dll";
    public const string IniFileName = "ReShade.ini";
    public const string MarkerFileName = ".pilotstrap-reshade";
    public const string DefaultPresetFileName = "PilotStrap - Nitidez.ini";
    public const string CustomPresetFileName = "PilotStrap - Personalizado.ini";
    public const long MaxImportedPresetBytes = 512 * 1024;

    private const string DllEntryName = "ReShade64.dll";
    private static readonly string[] VersionLeftovers = { IniFileName, "ReShade.log", "ReShadePreset.ini", MarkerFileName };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Presets prontos que usam só efeitos do pacote padrão (slim).</summary>
    private static readonly IReadOnlyDictionary<string, string> BuiltInPresets = new Dictionary<string, string>
    {
        [DefaultPresetFileName] = """
            Techniques=LumaSharpen@LumaSharpen.fx
            TechniqueSorting=LumaSharpen@LumaSharpen.fx

            [LumaSharpen.fx]
            sharp_strength=0.650000
            sharp_clamp=0.035000
            """,
        ["PilotStrap - Cores Vivas.ini"] = """
            Techniques=Vibrance@Vibrance.fx,LumaSharpen@LumaSharpen.fx
            TechniqueSorting=Vibrance@Vibrance.fx,LumaSharpen@LumaSharpen.fx

            [LumaSharpen.fx]
            sharp_strength=0.500000

            [Vibrance.fx]
            Vibrance=0.250000
            """,
        ["PilotStrap - Cinema.ini"] = """
            Techniques=Tonemap@Tonemap.fx,Vibrance@Vibrance.fx,LumaSharpen@LumaSharpen.fx
            TechniqueSorting=Tonemap@Tonemap.fx,Vibrance@Vibrance.fx,LumaSharpen@LumaSharpen.fx

            [Tonemap.fx]
            Gamma=1.050000
            Exposure=0.000000
            Saturation=0.100000
            Defog=0.000000

            [Vibrance.fx]
            Vibrance=0.150000

            [LumaSharpen.fx]
            sharp_strength=0.400000
            """,
        ["PilotStrap - Suave (FXAA).ini"] = """
            Techniques=FXAA@FXAA.fx,Deband@Deband.fx
            TechniqueSorting=FXAA@FXAA.fx,Deband@Deband.fx
            """
    };

    private readonly IsolatedEnvironment _env;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public ReShadeManager(IsolatedEnvironment env, HttpClient? http = null)
    {
        _env = env;
        _ownsHttp = http is null;
        _http = http ?? CreateHttpClient();

        RootDirectory = Path.Combine(env.RootDirectory, "ReShade");
        CacheDirectory = Path.Combine(RootDirectory, "Cache");
        PresetsDirectory = Path.Combine(RootDirectory, "Presets");
        ShadersDirectory = Path.Combine(RootDirectory, "reshade-shaders", "Shaders");
        TexturesDirectory = Path.Combine(RootDirectory, "reshade-shaders", "Textures");
        ScreenshotsDirectory = Path.Combine(RootDirectory, "Screenshots");
        DllCachePath = Path.Combine(RootDirectory, DllEntryName);
        SettingsPath = Path.Combine(RootDirectory, "reshade.json");

        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(PresetsDirectory);
        Settings = LoadSettings();
        EnsureBuiltInPresets();
    }

    public string RootDirectory { get; }
    public string CacheDirectory { get; }
    public string PresetsDirectory { get; }
    public string ShadersDirectory { get; }
    public string TexturesDirectory { get; }
    public string ScreenshotsDirectory { get; }
    public string DllCachePath { get; }
    public string SettingsPath { get; }
    public ReShadeSettings Settings { get; }

    public bool IsDllReady => File.Exists(DllCachePath);
    public bool AreShadersReady => Directory.Exists(ShadersDirectory) && Directory.EnumerateFiles(ShadersDirectory, "*.fx").Any();

    public ReShadeStatus GetStatus() => new(
        IsDllReady,
        AreShadersReady,
        Settings.InstalledVersion,
        Settings.DllSha256,
        ListShaderFiles().Count,
        ListPresetFiles().Count);

    // ===================== Download / instalação =====================

    [GeneratedRegex(@"ReShade_Setup_(?<v>\d+\.\d+\.\d+)\.exe", RegexOptions.IgnoreCase)]
    private static partial Regex SetupLinkRegex();

    /// <summary>Lê a versão mais recente (sem add-ons) na página oficial; cai na versão fixada se falhar.</summary>
    public async Task<string> ResolveLatestVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var html = await _http.GetStringAsync(HomePageUrl, ct);
            var match = SetupLinkRegex().Match(html);
            return match.Success ? match.Groups["v"].Value : PinnedVersion;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return PinnedVersion;
        }
    }

    public async Task DownloadAsync(IProgress<(string Status, double Progress)>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(CacheDirectory);

        progress?.Report(("ReShade: consultando versão oficial em reshade.me...", 0.05));
        var version = await ResolveLatestVersionAsync(ct);

        progress?.Report(($"ReShade: baixando instalador oficial {version}...", 0.15));
        var setupBytes = await DownloadBytesAsync(string.Format(SetupUrlFormat, version), ct);

        progress?.Report(("ReShade: extraindo ReShade64.dll...", 0.45));
        var dll = ExtractDllFromSetup(setupBytes)
                  ?? throw new InvalidDataException("ReShade64.dll não encontrado no instalador oficial do ReShade.");

        WriteFileAtomically(DllCachePath, dll);
        Settings.InstalledVersion = version;
        Settings.DllSha256 = Convert.ToHexString(SHA256.HashData(dll));
        Settings.DownloadedAtUtc = DateTimeOffset.UtcNow;
        SaveSettings();

        progress?.Report(("ReShade: baixando shaders padrão (reshade-shaders)...", 0.6));
        var shadersZip = await DownloadBytesAsync(ShadersZipUrl, ct);

        progress?.Report(("ReShade: extraindo shaders com segurança...", 0.85));
        InstallShaderPackage(shadersZip);

        EnsureBuiltInPresets();
        progress?.Report(($"ReShade {version} pronto ({ListShaderFiles().Count} shaders).", 1.0));
    }

    /// <summary>
    /// O instalador do ReShade é um .exe com um .zip anexado. Tenta abrir como zip direto e, se não
    /// der, procura a assinatura "PK\x03\x04" e abre a partir dela. Só aceita um PE válido ("MZ").
    /// </summary>
    public static byte[]? ExtractDllFromSetup(byte[] setupBytes)
    {
        var fromWhole = TryReadDllFromZip(setupBytes, 0);
        if (fromWhole is not null)
        {
            return fromWhole;
        }

        ReadOnlySpan<byte> signature = stackalloc byte[] { 0x50, 0x4B, 0x03, 0x04 };
        int searchFrom = 0;
        for (int attempt = 0; attempt < 64; attempt++)
        {
            int rel = setupBytes.AsSpan(searchFrom).IndexOf(signature);
            if (rel < 0)
            {
                break;
            }

            int offset = searchFrom + rel;
            var dll = TryReadDllFromZip(setupBytes, offset);
            if (dll is not null)
            {
                return dll;
            }

            searchFrom = offset + 1;
        }

        return null;
    }

    private static byte[]? TryReadDllFromZip(byte[] bytes, int offset)
    {
        try
        {
            using var ms = new MemoryStream(bytes, offset, bytes.Length - offset, writable: false);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.Name, DllEntryName, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length is <= 2 or > 64L * 1024 * 1024)
            {
                return null;
            }

            using var input = entry.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            var dll = output.ToArray();
            return dll.Length > 2 && dll[0] == (byte)'M' && dll[1] == (byte)'Z' ? dll : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Instala o .zip do reshade-shaders (pasta raiz "reshade-shaders-slim/Shaders" e "/Textures").</summary>
    public void InstallShaderPackage(byte[] zipBytes)
    {
        var staging = Path.Combine(CacheDirectory, "shaders_" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var ms = new MemoryStream(zipBytes, writable: false))
            {
                SafeZipExtractor.ExtractToDirectory(ms, staging);
            }

            var shadersSrc = FindChildDirectory(staging, "Shaders")
                             ?? throw new InvalidDataException("Pacote de shaders sem a pasta 'Shaders'.");
            var texturesSrc = FindChildDirectory(staging, "Textures");

            ReplaceDirectory(shadersSrc, ShadersDirectory);
            if (texturesSrc is not null)
            {
                ReplaceDirectory(texturesSrc, TexturesDirectory);
            }
            else
            {
                Directory.CreateDirectory(TexturesDirectory);
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    // ===================== Aplicar / remover na pasta da versão =====================

    /// <summary>Gancho chamado pelo launch do FreeStyle logo antes de abrir o Roblox.</summary>
    public Task PreLaunchAsync(string versionDirectory, CancellationToken ct = default)
    {
        if (Settings.Enabled && IsDllReady)
        {
            ApplyToVersion(versionDirectory);
        }
        else
        {
            RemoveFromVersion(versionDirectory);
        }

        return Task.CompletedTask;
    }

    public void ApplyToVersion(string versionDirectory)
    {
        if (!IsDllReady)
        {
            throw new InvalidOperationException("Baixe o ReShade antes de ativá-lo.");
        }

        if (!Directory.Exists(versionDirectory))
        {
            throw new DirectoryNotFoundException($"Pasta da versão não encontrada: {versionDirectory}");
        }

        EnsureVersionDirectoryIsOurs(versionDirectory);

        var presetPath = ResolvePresetPath(Settings.PresetFileName);
        File.Copy(DllCachePath, Path.Combine(versionDirectory, ProxyDllName), overwrite: true);
        File.WriteAllText(Path.Combine(versionDirectory, IniFileName), BuildReShadeIni(presetPath), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(versionDirectory, MarkerFileName), $"{Settings.InstalledVersion}|{Settings.DllSha256}|{DateTimeOffset.UtcNow:O}");
    }

    public void RemoveFromVersion(string versionDirectory)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return;
        }

        EnsureVersionDirectoryIsOurs(versionDirectory);

        var dllPath = Path.Combine(versionDirectory, ProxyDllName);
        if (File.Exists(dllPath) && (File.Exists(Path.Combine(versionDirectory, MarkerFileName)) || IsOurDll(dllPath)))
        {
            File.Delete(dllPath);
        }

        foreach (var leftover in VersionLeftovers)
        {
            var path = Path.Combine(versionDirectory, leftover);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public void RemoveFromAllVersions()
    {
        if (!Directory.Exists(_env.VersionsDirectory))
        {
            return;
        }

        foreach (var dir in Directory.GetDirectories(_env.VersionsDirectory))
        {
            RemoveFromVersion(dir);
        }
    }

    /// <summary>Desinstala: tira o ReShade de todas as versões e apaga DLL, shaders e cache (mantém os presets).</summary>
    public void Uninstall()
    {
        RemoveFromAllVersions();
        Settings.Enabled = false;
        Settings.InstalledVersion = null;
        Settings.DllSha256 = null;
        Settings.DownloadedAtUtc = null;
        SaveSettings();

        if (File.Exists(DllCachePath))
        {
            File.Delete(DllCachePath);
        }

        foreach (var dir in new[] { Path.Combine(RootDirectory, "reshade-shaders"), CacheDirectory })
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    public string BuildReShadeIni(string presetPath)
    {
        var cache = Path.Combine(CacheDirectory, "Intermediate");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(ScreenshotsDirectory);

        return string.Join("\r\n", new[]
        {
            "[GENERAL]",
            $"EffectSearchPaths={ShadersDirectory}\\**",
            $"TextureSearchPaths={TexturesDirectory}\\**",
            $"IntermediateCachePath={cache}",
            $"PresetPath={presetPath}",
            "PerformanceMode=1",
            "",
            "[INPUT]",
            "KeyOverlay=36,0,0,0",
            "KeyEffects=145,0,0,0",
            "",
            "[OVERLAY]",
            "TutorialProgress=4",
            "",
            "[SCREENSHOT]",
            $"SavePath={ScreenshotsDirectory}",
            ""
        });
    }

    // ===================== Presets e shaders =====================

    public IReadOnlyList<string> ListShaderFiles()
    {
        if (!Directory.Exists(ShadersDirectory))
        {
            return Array.Empty<string>();
        }

        return Directory.GetFiles(ShadersDirectory, "*.fx", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> ListPresetFiles()
    {
        return Directory.GetFiles(PresetsDirectory, "*.ini", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void SelectPreset(string presetFileName)
    {
        ResolvePresetPath(presetFileName);
        Settings.PresetFileName = presetFileName;
        SaveSettings();
    }

    public void SetEnabled(bool enabled)
    {
        Settings.Enabled = enabled;
        SaveSettings();
    }

    /// <summary>Gera um preset a partir dos shaders (.fx) escolhidos e o seleciona.</summary>
    public string CreateCustomPreset(IEnumerable<string> shaderFileNames)
    {
        var available = new HashSet<string>(ListShaderFiles(), StringComparer.OrdinalIgnoreCase);
        var chosen = shaderFileNames
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(available.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (chosen.Count == 0)
        {
            throw new InvalidOperationException("Escolha pelo menos um shader instalado.");
        }

        var techniques = string.Join(",", chosen.Select(fx => $"{Path.GetFileNameWithoutExtension(fx)}@{fx}"));
        var content = $"Techniques={techniques}\r\nTechniqueSorting={techniques}\r\n";
        File.WriteAllText(Path.Combine(PresetsDirectory, CustomPresetFileName), content, new UTF8Encoding(false));
        SelectPreset(CustomPresetFileName);
        return CustomPresetFileName;
    }

    /// <summary>Importa um preset .ini de outro lugar (ex.: baixado da internet) e o seleciona.</summary>
    public string ImportPreset(string sourcePath)
    {
        var info = new FileInfo(sourcePath);
        if (!info.Exists || !string.Equals(info.Extension, ".ini", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Selecione um arquivo de preset .ini do ReShade.");
        }

        if (info.Length > MaxImportedPresetBytes)
        {
            throw new InvalidOperationException("Preset grande demais para ser um .ini do ReShade.");
        }

        var content = File.ReadAllText(info.FullName);
        if (!content.Contains("Techniques=", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("O arquivo não parece um preset do ReShade (falta a linha Techniques=).");
        }

        var safeName = string.Concat(info.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        File.WriteAllText(Path.Combine(PresetsDirectory, safeName), content, new UTF8Encoding(false));
        SelectPreset(safeName);
        return safeName;
    }

    public void EnsureBuiltInPresets()
    {
        Directory.CreateDirectory(PresetsDirectory);
        foreach (var (name, content) in BuiltInPresets)
        {
            // Não sobrescreve: o ReShade salva no próprio .ini os ajustes feitos no overlay do jogo.
            var path = Path.Combine(PresetsDirectory, name);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, content.Replace("\n", "\r\n") + "\r\n", new UTF8Encoding(false));
            }
        }
    }

    private string ResolvePresetPath(string presetFileName)
    {
        var name = Path.GetFileName(presetFileName);
        var path = Path.Combine(PresetsDirectory, name);
        if (string.IsNullOrWhiteSpace(name) || !File.Exists(path))
        {
            throw new FileNotFoundException($"Preset não encontrado: {presetFileName}", path);
        }

        return path;
    }

    // ===================== Utilitários =====================

    /// <summary>Nunca mexe fora de %localappdata%\PilotStrapFreeStyle\Versions.</summary>
    private void EnsureVersionDirectoryIsOurs(string versionDirectory)
    {
        var versionsRoot = Path.GetFullPath(_env.VersionsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(versionDirectory);
        if (!full.StartsWith(versionsRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("O ReShade só pode ser instalado nas versões do PilotStrap FreeStyle.");
        }
    }

    private bool IsOurDll(string path)
    {
        if (string.IsNullOrEmpty(Settings.DllSha256))
        {
            return false;
        }

        using var stream = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), Settings.DllSha256, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<byte[]> DownloadBytesAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static string? FindChildDirectory(string root, string name)
    {
        var direct = Path.Combine(root, name);
        if (Directory.Exists(direct))
        {
            return direct;
        }

        return Directory.GetDirectories(root)
            .Select(d => Path.Combine(d, name))
            .FirstOrDefault(Directory.Exists);
    }

    private static void ReplaceDirectory(string source, string destination)
    {
        if (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        Directory.Move(source, destination);
    }

    private static void WriteFileAtomically(string path, byte[] content)
    {
        var tmp = path + ".part";
        File.WriteAllBytes(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }

    private ReShadeSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return JsonSerializer.Deserialize<ReShadeSettings>(File.ReadAllText(SettingsPath)) ?? new ReShadeSettings();
            }
        }
        catch (JsonException)
        {
        }

        return new ReShadeSettings();
    }

    public void SaveSettings() => File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, JsonOptions));

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PilotStrap-FreeStyle/1.3");
        return http;
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
