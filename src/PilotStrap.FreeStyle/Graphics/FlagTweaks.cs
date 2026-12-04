using System.IO;
using System.Text.RegularExpressions;
using PilotStrap.Core.Configuration;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>Uma escolha de um ajuste: o valor de cada flag do ajuste ("" = não grava, vale o visual/Roblox).</summary>
public sealed record FlagTweakChoice(string Label, IReadOnlyDictionary<string, string> Flags);

/// <summary>Ajuste de flags em português (estilo Voidstrap/Bloxstrap): o usuário escolhe, o PilotStrap escreve a flag.</summary>
public sealed record FlagTweak(string Icon, string Title, string Description, IReadOnlyList<FlagTweakChoice> Choices)
{
    /// <summary>Todas as flags que o ajuste mexe.</summary>
    public IReadOnlyList<string> Touched { get; } = Choices.SelectMany(c => c.Flags.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Padrão + uma escolha vira switch na tela; o resto vira lista.</summary>
    public bool IsToggle => Choices.Count == 2;
}

/// <summary>
/// Ajustes prontos da aba FFlags. A escolha 0 é sempre o padrão: apaga as flags do ajuste das "suas flags" e o valor
/// volta a vir do visual escolhido (ou do Roblox). Só usa flags da allowlist; ajuste com flag fora dela fica escondido.
/// </summary>
public static class FlagTweaks
{
    public const string Custom = "Personalizado (editor)";
    private const string FromVisual = "Do visual (padrão)";

    private static FlagTweakChoice C(string label, params (string Name, string Value)[] flags) =>
        new(label, flags.ToDictionary(f => f.Name, f => f.Value, StringComparer.OrdinalIgnoreCase));

    private static readonly string[] Lod =
    {
        "DFIntCSGLevelOfDetailSwitchingDistance", "DFIntCSGLevelOfDetailSwitchingDistanceL12",
        "DFIntCSGLevelOfDetailSwitchingDistanceL23", "DFIntCSGLevelOfDetailSwitchingDistanceL34"
    };

    public static readonly IReadOnlyList<FlagTweak> All = new[]
    {
        new FlagTweak("\uE7F4", "Motor gráfico", "Direct3D 11 é o mais estável. Vulkan às vezes rende mais em placas AMD; OpenGL é para PC antigo.", new[]
        {
            C(FromVisual, ("FFlagDebugGraphicsPreferD3D11", ""), ("FFlagDebugGraphicsPreferVulkan", ""), ("FFlagDebugGraphicsPreferOpenGL", "")),
            C("Direct3D 11", ("FFlagDebugGraphicsPreferD3D11", "True")),
            C("Vulkan", ("FFlagDebugGraphicsPreferD3D11", "False"), ("FFlagDebugGraphicsPreferVulkan", "True")),
            C("OpenGL", ("FFlagDebugGraphicsPreferD3D11", "False"), ("FFlagDebugGraphicsPreferOpenGL", "True"))
        }),
        new FlagTweak("\uE8B9", "Qualidade das texturas", "Baixa libera memória da placa de vídeo; Máxima deixa tudo nítido.", new[]
        {
            C(FromVisual, ("DFFlagTextureQualityOverrideEnabled", ""), ("DFIntTextureQualityOverride", "")),
            C("Baixa", ("DFFlagTextureQualityOverrideEnabled", "True"), ("DFIntTextureQualityOverride", "0")),
            C("Média", ("DFFlagTextureQualityOverrideEnabled", "True"), ("DFIntTextureQualityOverride", "1")),
            C("Alta", ("DFFlagTextureQualityOverrideEnabled", "True"), ("DFIntTextureQualityOverride", "2")),
            C("Máxima", ("DFFlagTextureQualityOverrideEnabled", "True"), ("DFIntTextureQualityOverride", "3"))
        }),
        new FlagTweak("\uE81E", "Antialiasing (bordas lisas)", "Suaviza as bordas serrilhadas. Mais amostras: mais bonito e mais pesado.", new[]
        {
            C(FromVisual, ("FIntDebugForceMSAASamples", "")),
            C("Desligado", ("FIntDebugForceMSAASamples", "0")),
            C("1x", ("FIntDebugForceMSAASamples", "1")),
            C("2x", ("FIntDebugForceMSAASamples", "2")),
            C("4x", ("FIntDebugForceMSAASamples", "4")),
            C("8x", ("FIntDebugForceMSAASamples", "8"))
        }),
        new FlagTweak("\uE7B3", "Nível de detalhe do render", "Força a qualidade interna do Roblox (1 a 21), sem depender do menu do jogo.", new[]
        {
            C(FromVisual, ("DFIntDebugFRMQualityLevelOverride", "")),
            C("Mínimo (1)", ("DFIntDebugFRMQualityLevelOverride", "1")),
            C("Médio (10)", ("DFIntDebugFRMQualityLevelOverride", "10")),
            C("Alto (14)", ("DFIntDebugFRMQualityLevelOverride", "14")),
            C("Máximo (21)", ("DFIntDebugFRMQualityLevelOverride", "21"))
        }),
        new FlagTweak("\uE909", "Grama", "Até onde a grama aparece. Sem grama ajuda bastante em mapas abertos.", new[]
        {
            C(FromVisual, ("FIntFRMMinGrassDistance", ""), ("FIntFRMMaxGrassDistance", "")),
            C("Sem grama", ("FIntFRMMinGrassDistance", "0"), ("FIntFRMMaxGrassDistance", "0")),
            C("Perto", ("FIntFRMMinGrassDistance", "100"), ("FIntFRMMaxGrassDistance", "300")),
            C("Longe", ("FIntFRMMinGrassDistance", "250"), ("FIntFRMMaxGrassDistance", "600"))
        }),
        new FlagTweak("\uE8A3", "Detalhe de objetos à distância", "Mínimo troca peças distantes por versões simples (mais FPS); Alto mantém o detalhe longe.", new[]
        {
            C(FromVisual, Lod.Select(n => (n, "")).ToArray()),
            C("Mínimo", Lod.Select(n => (n, "0")).ToArray()),
            C("Alto", Lod.Select((n, i) => (n, ((i + 1) * 1000).ToString())).ToArray())
        }),
        new FlagTweak("\uE793", "Iluminação", "Congelada para de recalcular luz e sombra das peças: mais FPS, mas a luz não muda com o tempo.", new[]
        {
            C(FromVisual, ("DFFlagDebugPauseVoxelizer", "")),
            C("Atualizando", ("DFFlagDebugPauseVoxelizer", "False")),
            C("Congelada", ("DFFlagDebugPauseVoxelizer", "True"))
        }),
        new FlagTweak("\uE740", "Tela cheia exclusiva (Alt+Enter)", "Alt+Enter usa a tela cheia de verdade do Windows: menos atraso, mas trocar de janela demora mais.", new[]
        {
            C("Padrão", ("FFlagHandleAltEnterFullscreenManually", "")),
            C("Ligado", ("FFlagHandleAltEnterFullscreenManually", "False"))
        }),
        new FlagTweak("\uE7F8", "Ignorar a escala do Windows (DPI)", "Em telas com zoom de 125%/150%, renderiza na resolução real: imagem mais nítida, interface menor.", new[]
        {
            C("Padrão", ("DFFlagDisableDPIScale", "")),
            C("Ligado", ("DFFlagDisableDPIScale", "True"))
        }),
        new FlagTweak("\uE706", "Céu cinza neutro", "Troca o céu dos jogos por um cinza liso, sem nuvens nem sol.", new[]
        {
            C("Padrão", ("FFlagDebugSkyGray", "")),
            C("Ligado", ("FFlagDebugSkyGray", "True"))
        })
    };

    /// <summary>Ajustes cujas flags estão todas na allowlist em uso.</summary>
    public static IReadOnlyList<FlagTweak> Available(IReadOnlySet<string> allowed) =>
        All.Where(t => t.Touched.All(allowed.Contains)).ToList();

    /// <summary>Índice da escolha que bate com as suas flags; -1 = mexido no editor (não bate com nenhuma).</summary>
    public static int CurrentChoice(FlagTweak tweak, IReadOnlyDictionary<string, string> userFlags)
    {
        for (int i = 0; i < tweak.Choices.Count; i++)
        {
            var choice = tweak.Choices[i];
            if (tweak.Touched.All(name => string.Equals(
                    choice.Flags.TryGetValue(name, out var want) ? want : string.Empty,
                    TryGet(userFlags, name) ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Grava a escolha nas suas flags: apaga as do ajuste e põe as da escolha (valor vazio = não grava).</summary>
    public static void Apply(FlagTweak tweak, int choiceIndex, IDictionary<string, string> userFlags)
    {
        foreach (var key in userFlags.Keys.Where(k => tweak.Touched.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            userFlags.Remove(key);
        }

        foreach (var kv in tweak.Choices[choiceIndex].Flags.Where(kv => kv.Value.Length > 0))
        {
            userFlags[kv.Key] = kv.Value;
        }
    }

    private static string? TryGet(IReadOnlyDictionary<string, string> flags, string name) =>
        flags.TryGetValue(name, out var v) ? v
        : flags.FirstOrDefault(kv => kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
}

/// <summary>Perfis de flags com nome (estilo Froststrap): Config\flag-profiles\&lt;nome&gt;.json, formato do editor.</summary>
public static partial class FlagProfiles
{
    public const int MaxNameLength = 40;

    [GeneratedRegex(@"^[\p{L}\p{N} _\-]+$")]
    private static partial Regex NameRegex();

    public static string Folder(IsolatedEnvironment env) => Path.Combine(env.ConfigDirectory, "flag-profiles");

    /// <summary>Nome limpo, ou null se não servir (vazio, longo, com / \ . etc.): ele vira nome de arquivo.</summary>
    public static string? CleanName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        return trimmed.Length is > 0 and <= MaxNameLength && NameRegex().IsMatch(trimmed) ? trimmed : null;
    }

    public static IReadOnlyList<string> List(IsolatedEnvironment env) =>
        Directory.Exists(Folder(env))
            ? Directory.EnumerateFiles(Folder(env), "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>()
                .Where(n => CleanName(n) is not null).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<string>();

    public static void Save(IsolatedEnvironment env, string cleanName, IReadOnlyDictionary<string, string> flags)
    {
        Directory.CreateDirectory(Folder(env));
        File.WriteAllText(Path.Combine(Folder(env), cleanName + ".json"), CustomFlagEditor.Export(flags));
    }

    /// <summary>Lê o perfil pela mesma validação do importar (arquivo editado à mão não fura a allowlist).</summary>
    public static FlagImportResult Load(IsolatedEnvironment env, string cleanName, IReadOnlySet<string> allowed) =>
        CustomFlagEditor.Import(File.ReadAllText(Path.Combine(Folder(env), cleanName + ".json")), allowed);

    public static void Delete(IsolatedEnvironment env, string cleanName) =>
        File.Delete(Path.Combine(Folder(env), cleanName + ".json"));

    // ----- Código de perfil (compartilhar sem servidor: cola no Discord, o outro importa) -----

    public const string CodePrefix = "PS1-";
    public const int MaxCodeLength = 20_000;
    public const int MaxDecodedBytes = 64 * 1024;

    /// <summary>Flags → "PS1-..." (JSON compacto, Deflate, Base64 de URL). O código não carrega nada além das flags.</summary>
    public static string ToShareCode(IReadOnlyDictionary<string, string> flags)
    {
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            flags.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(kv => kv.Key, kv => kv.Value));
        using var buffer = new MemoryStream();
        using (var deflate = new System.IO.Compression.DeflateStream(buffer, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(json);
        }

        return CodePrefix + Convert.ToBase64String(buffer.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// "PS1-..." → flags, pela mesma validação do importar (allowlist no jogo; no Studio, <paramref name="anyValidName"/>).
    /// Código estranho, grande demais ou que descompacta demais vira um item em Ignored, nunca exceção.
    /// </summary>
    public static FlagImportResult FromShareCode(string? code, IReadOnlySet<string> allowed, bool anyValidName = false)
    {
        static FlagImportResult Bad(string why) =>
            new(new Dictionary<string, string>(), new[] { new IgnoredFlag("(código)", why) });

        var text = code?.Trim() ?? string.Empty;
        if (!text.StartsWith(CodePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Bad("não é um código do PilotStrap (começa com PS1-)");
        }

        if (text.Length > MaxCodeLength)
        {
            return Bad("código grande demais");
        }

        try
        {
            var b64 = text[CodePrefix.Length..].Replace('-', '+').Replace('_', '/');
            var packed = Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='));
            using var deflate = new System.IO.Compression.DeflateStream(new MemoryStream(packed), System.IO.Compression.CompressionMode.Decompress);
            var output = new byte[MaxDecodedBytes + 1];
            int total = 0, read;
            while (total <= MaxDecodedBytes && (read = deflate.Read(output, total, output.Length - total)) > 0)
            {
                total += read;
            }

            return total > MaxDecodedBytes
                ? Bad("código descompacta demais")
                : CustomFlagEditor.Import(System.Text.Encoding.UTF8.GetString(output, 0, total), allowed, anyValidName);
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            return Bad("código quebrado (faltou um pedaço ao copiar?)");
        }
    }
}
