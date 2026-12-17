using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.FreeStyle.Graphics;
using PilotStrap.FreeStyle.Performance;
using PilotStrap.FreeStyle.Play;
using PilotStrap.FreeStyle.ReShade;
using PilotStrap.FreeStyle.Studio;

namespace PilotStrap.FreeStyle;

/// <summary>
/// Backup das configurações num .zip. O arquivo pode vir de outra pessoa, então só entram nomes conhecidos, cada um com o
/// formato certo, e o que é deste PC (versão instalada do Roblox, DLL do ReShade) nunca é trocado.
/// </summary>
public static class SettingsBackup
{
    private const string ManifestName = "pilotstrap-backup.json";
    private const string LauncherName = "Config/launcher.json";
    private const string IntegrationsName = "Config/integrations.json";
    private const string ReShadeName = "ReShade/reshade.json";
    private const string StudioName = "Studio/Config/studio.json";
    private const string HistoryName = "History/recent-games.json";
    private const string ProfilesPrefix = "Config/flag-profiles/";
    private const int FormatVersion = 1;
    private const int MaxEntryBytes = 2 * 1024 * 1024;
    private const int MaxEntries = 200;
    private const long MaxTotalBytes = 20 * 1024 * 1024;
    private const long MaxPlaySeconds = 100L * 366 * 24 * 3600; // 100 anos: acima disso a soma e o TimeSpan estouram
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static readonly Dictionary<string, Type> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [LauncherName] = typeof(LauncherConfig),
        ["Config/fps.json"] = typeof(FreeStyleFpsSettings),
        ["Config/visual.json"] = typeof(FreeStyleVisualSettings),
        [IntegrationsName] = typeof(List<IntegrationApp>),
        [ReShadeName] = typeof(ReShadeSettings),
        [StudioName] = typeof(StudioSettings),
        [HistoryName] = typeof(List<RecentGame>),
    };

    /// <summary>Campos que descrevem este PC e não a escolha do jogador.</summary>
    private static readonly Dictionary<string, string[]> LocalFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [LauncherName] = [nameof(LauncherConfig.InstalledVersionHash)],
        [StudioName] = [nameof(StudioSettings.InstalledVersionHash)],
        [ReShadeName] = [nameof(ReShadeSettings.InstalledVersion), nameof(ReShadeSettings.DllSha256), nameof(ReShadeSettings.DownloadedAtUtc)],
    };

    /// <summary>Só troca um backup que já existia depois de conferir que o novo dá para restaurar.</summary>
    public static void Export(IsolatedEnvironment env, string zipPath, bool includeHistory) => WriteZip(env, zipPath, includeHistory, verify: true);

    private static void WriteZip(IsolatedEnvironment env, string zipPath, bool includeHistory, bool verify)
    {
        var files = ReadCurrent(env);
        if (!includeHistory)
        {
            files.Remove(HistoryName);
        }

        var tmp = zipPath + ".part";
        File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            void Add(string name, byte[] bytes)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(bytes);
            }

            Add(ManifestName, JsonSerializer.SerializeToUtf8Bytes(new Manifest(FormatVersion)));
            foreach (var (name, bytes) in files)
            {
                Add(name, bytes);
            }
        }

        if (verify)
        {
            try
            {
                Read(tmp);
            }
            catch (InvalidDataException)
            {
                File.Delete(tmp);
                throw;
            }
        }

        File.Move(tmp, zipPath, overwrite: true);
    }

    /// <summary>Lê e confere o backup inteiro sem gravar nada. Lança <see cref="InvalidDataException"/> com o motivo.</summary>
    public static Dictionary<string, byte[]> Read(string zipPath)
    {
        if (new FileInfo(zipPath).Length > MaxTotalBytes)
        {
            throw new InvalidDataException("O arquivo é grande demais para ser um backup do PilotStrap.");
        }

        using var zip = Open(zipPath);
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("O arquivo tem itens demais para ser um backup do PilotStrap.");
        }

        var manifest = zip.GetEntry(ManifestName) ?? throw new InvalidDataException("Esse arquivo não é um backup do PilotStrap.");
        if (((Manifest)Parse(manifest, typeof(Manifest))).Version != FormatVersion)
        {
            throw new InvalidDataException("Esse backup é de outra versão do PilotStrap e não dá para ler.");
        }

        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries.Where(e => e.FullName != ManifestName))
        {
            var type = Known.GetValueOrDefault(entry.FullName) ?? (IsProfile(entry.FullName) ? typeof(JsonObject) : null);
            if (type is null)
            {
                throw new InvalidDataException($"O backup tem um arquivo desconhecido: {entry.FullName}");
            }

            // Regravado a partir do objeto lido: campo repetido ou desconhecido não chega ao disco.
            if (!files.TryAdd(entry.FullName, JsonSerializer.SerializeToUtf8Bytes(Parse(entry, type), type, Indented)))
            {
                throw new InvalidDataException($"{entry.FullName} aparece duas vezes no backup.");
            }

            total += files[entry.FullName].Length;
            if (total > MaxTotalBytes)
            {
                throw new InvalidDataException("O conteúdo do backup é grande demais.");
            }
        }

        if (!files.ContainsKey(LauncherName))
        {
            throw new InvalidDataException("O backup está incompleto: falta a configuração principal.");
        }

        return files;
    }

    /// <summary>Programas que o backup faria abrir junto com o Roblox (para a pessoa conferir antes).</summary>
    public static IReadOnlyList<IntegrationApp> Programs(Dictionary<string, byte[]> files) =>
        files.TryGetValue(IntegrationsName, out var bytes)
            ? JsonSerializer.Deserialize<List<IntegrationApp>>(bytes)!.Where(a => IntegrationStore.Validate(a.Path, requireExists: false) is null).ToList()
            : [];

    /// <summary>
    /// Troca as configurações pelas do backup e devolve o caminho da cópia de segurança feita antes. Sem histórico no
    /// backup, o histórico atual fica. Se algo falhar no meio, o estado anterior volta.
    /// </summary>
    public static string Restore(IsolatedEnvironment env, Dictionary<string, byte[]> files, bool includePrograms)
    {
        var before = ReadCurrent(env);
        var target = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase);
        KeepCurrent(HistoryName, when: !files.ContainsKey(HistoryName));
        KeepCurrent(IntegrationsName, when: !includePrograms);
        foreach (var (name, fields) in LocalFields)
        {
            if (target.TryGetValue(name, out var bytes))
            {
                target[name] = CopyLocalFields(bytes, before.GetValueOrDefault(name), fields);
            }
        }

        var folder = Path.Combine(env.RootDirectory, "Backups");
        Directory.CreateDirectory(folder);
        var safety = Path.Combine(folder, $"antes-de-restaurar-{DateTime.Now:yyyyMMdd-HHmmss-fff}.zip");
        WriteZip(env, safety, includeHistory: true, verify: false); // guarda até configuração quebrada

        try
        {
            Replace(env, target);
        }
        catch
        {
            PutBack(env, before, target.Keys);
            throw;
        }

        return safety;

        void KeepCurrent(string name, bool when)
        {
            if (!when)
            {
                return;
            }

            target.Remove(name);
            if (before.TryGetValue(name, out var current))
            {
                target[name] = current;
            }
        }
    }

    private static void Replace(IsolatedEnvironment env, Dictionary<string, byte[]> files)
    {
        // Primeiro grava tudo ao lado (disco cheio falha aqui, sem tocar em nada); depois só troca.
        foreach (var (name, bytes) in files)
        {
            var path = PathOf(env, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".part", bytes);
        }

        foreach (var name in files.Keys)
        {
            File.Move(PathOf(env, name) + ".part", PathOf(env, name), overwrite: true);
        }

        foreach (var name in ReadCurrent(env).Keys.Where(name => !files.ContainsKey(name)))
        {
            File.Delete(PathOf(env, name));
        }
    }

    /// <summary>Desfaz uma troca pela metade. Um arquivo bloqueado não impede os outros de voltarem.</summary>
    private static void PutBack(IsolatedEnvironment env, Dictionary<string, byte[]> before, IEnumerable<string> incoming)
    {
        foreach (var name in before.Keys.Union(incoming, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(PathOf(env, name) + ".part");
                if (!before.TryGetValue(name, out var bytes))
                {
                    File.Delete(PathOf(env, name));
                }
                else if (!File.Exists(PathOf(env, name)) || !File.ReadAllBytes(PathOf(env, name)).AsSpan().SequenceEqual(bytes))
                {
                    File.WriteAllBytes(PathOf(env, name), bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string ProfileName(string profile) => $"{ProfilesPrefix}{profile}.json";

    private static Dictionary<string, byte[]> ReadCurrent(IsolatedEnvironment env)
    {
        var names = Known.Keys.Concat(FlagProfiles.List(env).Select(ProfileName));
        return names.Where(name => File.Exists(PathOf(env, name)))
            .ToDictionary(name => name, name => File.ReadAllBytes(PathOf(env, name)), StringComparer.OrdinalIgnoreCase);
    }

    private static string PathOf(IsolatedEnvironment env, string name) => Path.Combine(env.RootDirectory, name.Replace('/', Path.DirectorySeparatorChar));

    private static bool IsProfile(string name) =>
        name.StartsWith(ProfilesPrefix, StringComparison.OrdinalIgnoreCase)
        && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
        && name[ProfilesPrefix.Length..^5] is var profile && FlagProfiles.CleanName(profile) == profile;

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        // O tamanho declarado no zip pode mentir: conta o que sai de verdade.
        using var stream = entry.Open();
        var buffer = new byte[MaxEntryBytes + 1];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read > MaxEntryBytes ? throw new InvalidDataException($"{entry.FullName} é grande demais.") : buffer[..read];
    }

    private sealed record Manifest(int Version);

    private static ZipArchive Open(string zipPath)
    {
        try
        {
            return ZipFile.OpenRead(zipPath);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("Esse arquivo não é um backup do PilotStrap ou está corrompido.");
        }
    }

    private static object Parse(ZipArchiveEntry entry, Type type)
    {
        try
        {
            if (JsonSerializer.Deserialize(ReadEntry(entry), type) is { } value && IsUsable(value))
            {
                if (value is List<RecentGame> games)
                {
                    DropForeignImages(games);
                }

                return value;
            }
        }
        catch (JsonException)
        {
        }

        throw new InvalidDataException($"{entry.FullName} está corrompido no backup.");
    }

    /// <summary>O JSON aceita null em qualquer lugar; nestes campos o app quebraria ao abrir.</summary>
    private static bool IsUsable(object value) => value switch
    {
        LauncherConfig c => AreUsable(c.UserCustomFlags) && c.RobloxLogRetentionDays is >= 0 and <= 365
            && c.GameFlagProfiles.All(p => p is { PlaceId: > 0 } && IsPlainText(p.GameName, 260) && FlagProfiles.CleanName(p.Profile) is not null),
        StudioSettings s => AreUsable(s.Flags),
        ReShadeSettings r => r.PresetFileName is not null,
        List<IntegrationApp> apps => apps.Count <= IntegrationStore.MaxApps && apps.All(a => IsPlainText(a?.Name, 260) && IsPlainText(a?.Path, 260) && IsPlainText(a?.Arguments, IntegrationStore.MaxArguments) && (a!.GameName is null || IsPlainText(a.GameName, 260))),
        List<RecentGame> games => games.All(g => g is { PlaceId: not null, Name: not null, PlaySeconds: >= 0 and <= MaxPlaySeconds }) && games.Sum(g => g.PlaySeconds) <= MaxPlaySeconds
            && games.All(g => g.DaySeconds.Count <= 7 && g.DaySeconds.Values.All(s => s is >= 0 and <= 2 * 24 * 3600)),
        _ => true
    };

    /// <summary>O app trata "FFlagX" e "fflagx" como a mesma flag: repetida, ele quebraria ao carregar.</summary>
    private static bool AreUsable(Dictionary<string, string>? flags) =>
        flags is not null && flags.Values.All(v => v is not null) && flags.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == flags.Count;

    /// <summary>O backup liga a limpeza automática de arquivos do Roblox (a pessoa precisa saber antes).</summary>
    public static bool TurnsOnCleanup(Dictionary<string, byte[]> files, LauncherConfig current)
    {
        var incoming = JsonSerializer.Deserialize<LauncherConfig>(files[LauncherName])!;
        return (incoming.ClearRobloxTempBeforeLaunch && !current.ClearRobloxTempBeforeLaunch)
               || (incoming.RobloxLogRetentionDays > 0 && current.RobloxLogRetentionDays == 0);
    }

    /// <summary>Caractere invisível ou que inverte o texto poderia esconder um programa na tela de confirmação.</summary>
    private static bool IsPlainText(string? text, int max) =>
        text is not null && text.Length <= max && !text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);

    /// <summary>A tela baixa as imagens sozinha: um endereço de fora do Roblox contaria a quem fez o backup que ele foi aberto.</summary>
    private static void DropForeignImages(List<RecentGame> games)
    {
        static string? Keep(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase) ? url : null;

        foreach (var game in games)
        {
            game.IconUrl = Keep(game.IconUrl);
            game.ThumbnailUrl = Keep(game.ThumbnailUrl);
        }
    }

    private static byte[] CopyLocalFields(byte[] incoming, byte[]? current, string[] fields)
    {
        var result = (JsonObject)JsonNode.Parse(incoming)!;
        JsonObject? local;
        try
        {
            local = current is null ? null : JsonNode.Parse(current) as JsonObject;
        }
        catch (JsonException)
        {
            local = null; // configuração atual quebrada: é justamente um motivo para restaurar
        }

        foreach (var field in fields)
        {
            result.Remove(field);
            if (local?[field] is { } value)
            {
                result[field] = value.DeepClone();
            }
        }

        return JsonSerializer.SerializeToUtf8Bytes(result, Indented);
    }
}
