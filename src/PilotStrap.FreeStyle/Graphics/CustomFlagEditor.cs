using System.Globalization;
using System.Text.Json;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>Tipo de valor que uma FastFlag espera, pelo prefixo do nome.</summary>
public enum FlagValueKind
{
    Toggle,
    Number,
    Text
}

/// <summary>Uma flag ignorada no importar, com o motivo em português.</summary>
public sealed record IgnoredFlag(string Name, string Reason);

public sealed record FlagImportResult(IReadOnlyDictionary<string, string> Accepted, IReadOnlyList<IgnoredFlag> Ignored);

/// <summary>
/// Regras do editor de FastFlags do FreeStyle (página "Flags"). Só aceita nomes da allowlist que o Roblox publica
/// (<see cref="LiveFlagAllowlist"/>) e confere o valor pelo tipo da flag. Inspirado no editor do Bloxstrap/Fishstrap,
/// mas sem o modo "qualquer flag": o que não está na lista o Roblox ignora mesmo.
/// </summary>
public static class CustomFlagEditor
{
    public const int MaxTextLength = 512;

    /// <summary>Flags que outras páginas controlam: o editor não deixa sobrescrever.</summary>
    public static readonly IReadOnlyDictionary<string, string> Reserved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["DFIntTaskSchedulerTargetFps"] = "o FPS é escolhido na página Gráficos"
    };

    public static FlagValueKind KindOf(string name)
    {
        var core = name.TrimStart('D', 'S');
        return core.StartsWith("FFlag", StringComparison.Ordinal) ? FlagValueKind.Toggle
            : core.StartsWith("FInt", StringComparison.Ordinal) || core.StartsWith("FLog", StringComparison.Ordinal) ? FlagValueKind.Number
            : FlagValueKind.Text;
    }

    public static string KindHint(FlagValueKind kind) => kind switch
    {
        FlagValueKind.Toggle => "liga/desliga: True ou False",
        FlagValueKind.Number => "número inteiro",
        _ => "texto"
    };

    /// <summary>Nome como está na allowlist (o Roblox diferencia maiúsculas), ou null se não estiver nela.</summary>
    public static string? CanonicalName(string? name, IReadOnlySet<string> allowed)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        return allowed.FirstOrDefault(a => string.Equals(a, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Confere nome e valor. Devolve null se estiver ok (com nome/valor normalizados), senão o motivo.</summary>
    /// <param name="anyValidName">Studio: aceita qualquer nome de flag bem formado (a allowlist do Roblox não vale lá).</param>
    public static string? Validate(string? name, string? value, IReadOnlySet<string> allowed, out string canonicalName, out string normalizedValue, bool anyValidName = false)
    {
        canonicalName = string.Empty;
        normalizedValue = string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Escolha uma flag da lista.";
        }

        if (anyValidName)
        {
            if (!LiveFlagAllowlist.IsValidFlagName(name.Trim()))
            {
                return $"{name.Trim()} não parece nome de flag (ex.: FFlagAlgumaCoisa, DFIntAlgumaCoisa).";
            }
        }
        else if (Reserved.TryGetValue(name.Trim(), out var why))
        {
            return $"{name.Trim()} não pode ser mudada aqui: {why}.";
        }

        var canonical = anyValidName ? name.Trim() : CanonicalName(name, allowed);
        if (canonical is null)
        {
            return $"{name.Trim()} não está na lista de flags que o Roblox aceita (ele ignoraria).";
        }

        canonicalName = canonical;
        var raw = (value ?? string.Empty).Trim();
        switch (KindOf(canonical))
        {
            case FlagValueKind.Toggle:
                if (raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1")
                {
                    normalizedValue = "True";
                }
                else if (raw.Equals("false", StringComparison.OrdinalIgnoreCase) || raw == "0")
                {
                    normalizedValue = "False";
                }
                else
                {
                    return "Essa flag é liga/desliga: use True ou False.";
                }

                return null;

            case FlagValueKind.Number:
                if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    || number is < int.MinValue or > int.MaxValue)
                {
                    return "Essa flag espera um número inteiro (ex.: 0, 1, 250).";
                }

                normalizedValue = number.ToString(CultureInfo.InvariantCulture);
                return null;

            default:
                if (raw.Length > MaxTextLength || raw.Any(char.IsControl))
                {
                    return $"Texto inválido (até {MaxTextLength} caracteres, sem quebra de linha).";
                }

                normalizedValue = raw;
                return null;
        }
    }

    /// <summary>
    /// Lê um JSON de flags (formato do ClientAppSettings.json / Bloxstrap: {"Nome": valor}). Valores podem vir como
    /// texto, número ou true/false. O que não está na lista ou tem valor errado vai para <c>Ignored</c> com o motivo.
    /// </summary>
    public static FlagImportResult Import(string? json, IReadOnlySet<string> allowed, bool anyValidName = false)
    {
        var accepted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ignored = new List<IgnoredFlag>();
        if (string.IsNullOrWhiteSpace(json))
        {
            ignored.Add(new IgnoredFlag("(vazio)", "não havia nada para importar"));
            return new FlagImportResult(accepted, ignored);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            ignored.Add(new IgnoredFlag("(JSON)", "o texto não é um JSON válido"));
            return new FlagImportResult(accepted, ignored);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                ignored.Add(new IgnoredFlag("(JSON)", "esperava um objeto {\"Flag\": valor}"));
                return new FlagImportResult(accepted, ignored);
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                string? raw = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    JsonValueKind.True => "True",
                    JsonValueKind.False => "False",
                    _ => null
                };

                if (raw is null)
                {
                    ignored.Add(new IgnoredFlag(prop.Name, "valor em formato desconhecido"));
                    continue;
                }

                var error = Validate(prop.Name, raw, allowed, out var canonical, out var normalized, anyValidName);
                if (error is null)
                {
                    accepted[canonical] = normalized;
                }
                else
                {
                    ignored.Add(new IgnoredFlag(prop.Name, error));
                }
            }
        }

        return new FlagImportResult(accepted, ignored);
    }

    /// <summary>JSON indentado e em ordem alfabética, pronto para colar em outro bootstrapper ou guardar.</summary>
    public static string Export(IReadOnlyDictionary<string, string> flags) =>
        JsonSerializer.Serialize(
            flags.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(kv => kv.Key, kv => kv.Value),
            JsonOptions);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Sugestões para o que foi digitado: primeiro as que começam com o texto, depois as que contêm.</summary>
    public static IReadOnlyList<string> Suggest(string? typed, IEnumerable<string> allowed, int max = 8)
    {
        var text = typed?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return Array.Empty<string>();
        }

        return allowed
            .Where(a => a.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(a => a, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();
    }
}
