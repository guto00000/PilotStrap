using System.IO;
using System.Text.RegularExpressions;

namespace PilotStrap.FreeStyle;

/// <summary>
/// Erros de "arquivo travado / sem permissão" ao gravar as configurações (antivírus segurando o arquivo, Roblox aberto,
/// pasta somente leitura). Viram um aviso em português em vez de derrubar o app. Erros de rede não entram aqui.
/// </summary>
public static partial class SaveErrors
{
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private const int HandleDiskFull = unchecked((int)0x80070027);
    private const int DiskFull = unchecked((int)0x80070070);

    public static bool IsFileProblem(Exception ex) =>
        ex is UnauthorizedAccessException
        || (ex is IOException && ex.HResult is AccessDenied or SharingViolation or LockViolation or HandleDiskFull or DiskFull);

    [GeneratedRegex(@"'([^']+)'")]
    private static partial Regex QuotedPath();

    public static string Describe(Exception ex)
    {
        if (ex.HResult is HandleDiskFull or DiskFull)
        {
            return "Não salvou: o disco está cheio. Libere espaço e repita.";
        }

        var match = QuotedPath().Match(ex.Message);
        var file = match.Success ? Path.GetFileName(match.Groups[1].Value) : null;
        var what = string.IsNullOrEmpty(file) ? "arquivo bloqueado" : $"{file} bloqueado";
        return $"Não salvou: {what}. Feche o Roblox e repita.";
    }

    /// <summary>Versão longa (janela de aviso), com a dica do antivírus.</summary>
    public static string DescribeLong(Exception ex) =>
        Describe(ex) + " Se continuar, veja se o antivírus está bloqueando a pasta do PilotStrap em %LOCALAPPDATA%.";
}
