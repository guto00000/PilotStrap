using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.FreeStyle.Updates;

namespace PilotStrap.FreeStyle;

/// <summary>
/// Registro local de erros (Logs\erros.log) e o texto do botão "Copiar diagnóstico". Nada é enviado sozinho, e o nome
/// do usuário do Windows sai do texto antes de ir para o disco.
/// </summary>
public static class ErrorReport
{
    public const int MaxErrors = 5;
    private const int MaxErrorChars = 6000;
    private const string Separator = "=====";
    private static readonly object Sync = new();

    public static string FilePath(IsolatedEnvironment env) => Path.Combine(env.LogsDirectory, "erros.log");

    /// <summary>Guarda os últimos erros. Nunca lança: é chamado quando o app já está caindo.</summary>
    public static void Write(IsolatedEnvironment env, Exception error)
    {
        try
        {
            var text = error.ToString();
            var entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} · v{FreeStyleUpdateChecker.CurrentVersion}\n{(text.Length > MaxErrorChars ? text[..MaxErrorChars] : text)}";
            lock (Sync)
            {
                var entries = ReadEntries(env).Append(Scrub(entry)).TakeLast(MaxErrors);
                Directory.CreateDirectory(env.LogsDirectory);
                File.WriteAllText(FilePath(env), string.Join($"\n{Separator}\n", entries));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string[] ReadEntries(IsolatedEnvironment env) =>
        File.Exists(FilePath(env))
            ? File.ReadAllText(FilePath(env)).Split($"\n{Separator}\n", StringSplitOptions.RemoveEmptyEntries)
            : [];

    /// <summary>Texto para colar num pedido de ajuda: versões, opções ligadas e últimos erros.</summary>
    public static string Build(IsolatedEnvironment env, LauncherConfig config, bool reshadeOn, string visual)
    {
        static string OnOff(bool on) => on ? "ligado" : "desligado";
        string errors;
        try
        {
            errors = ReadEntries(env) is { Length: > 0 } entries ? string.Join($"\n{Separator}\n", entries.Reverse()) : "nenhum";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors = "não deu para ler o erros.log";
        }

        var text = new StringBuilder()
            .AppendLine($"PilotStrap FreeStyle {FreeStyleUpdateChecker.CurrentVersion}")
            .AppendLine($"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}")
            .AppendLine($"Roblox: {config.InstalledVersionHash ?? "não instalado"}")
            .AppendLine($"FPS: {config.TargetFps} | Visual: {visual} | ReShade: {OnOff(reshadeOn)} | Flags suas: {config.UserCustomFlags.Count}")
            .AppendLine($"Modo 0ms: {OnOff(config.ZeroMsMode)} | Aviso do servidor: {OnOff(config.ShowServerNotice)} | Cidade do servidor: {OnOff(config.EnableServerRegionTelemetry)}")
            .AppendLine($"Discord: {OnOff(config.EnableDiscordRichPresence)} | Fonte trocada: {OnOff(config.CustomFontFileName is not null)} | Cursor trocado: {OnOff(config.CustomCursorFileName is not null)}")
            .AppendLine()
            .AppendLine("Últimos erros (o mais novo primeiro):")
            .Append(errors);
        return Scrub(text.ToString());
    }

    /// <summary>Tira a pasta e o nome do usuário do Windows.</summary>
    public static string Scrub(string text) => Scrub(text,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

    public static string Scrub(string text, string profileFolder, string userName)
    {
        if (profileFolder.Length > 3)
        {
            text = text.Replace(profileFolder, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        // Nome de 1 ou 2 letras aparece dentro de qualquer palavra; a pasta acima já cobre o caso comum.
        return userName.Length > 2 ? text.Replace(userName, "(usuário)", StringComparison.OrdinalIgnoreCase) : text;
    }
}
