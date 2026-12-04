using System.IO;

namespace PilotStrap.Core.Telemetry;

/// <summary>
/// Apaga logs antigos do Roblox (%LOCALAPPDATA%\Roblox\logs), que acumulam centenas de MB. Opcional e só no
/// FreeStyle: em liga, o PC check pode pedir esses logs, então a Leagues nunca apaga nada.
/// </summary>
public static class RobloxLogCleaner
{
    public static string DefaultLogsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    /// <summary>Apaga os .log com última escrita há mais de <paramref name="maxAge"/>. Arquivo em uso fica. Devolve quantos apagou.</summary>
    public static int DeleteOlderThan(string logsDirectory, TimeSpan maxAge, DateTime nowUtc)
    {
        if (maxAge <= TimeSpan.Zero || !Directory.Exists(logsDirectory))
        {
            return 0;
        }

        int deleted = 0;
        foreach (var file in new DirectoryInfo(logsDirectory).EnumerateFiles("*.log"))
        {
            if (nowUtc - file.LastWriteTimeUtc <= maxAge)
            {
                continue;
            }

            try
            {
                file.Delete();
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // em uso pelo Roblox ou sem permissão: fica para a próxima
            }
        }

        return deleted;
    }

    /// <summary>%TEMP%\Roblox: cache de downloads do cliente (sons, imagens, http) que o Roblox refaz sozinho.</summary>
    public static string DefaultTempDirectory => Path.Combine(Path.GetTempPath(), "Roblox");

    /// <summary>Apaga tudo dentro da pasta (não a pasta). Arquivo em uso fica. Devolve quantos arquivos apagou.</summary>
    public static int ClearDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        int deleted = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            try
            {
                file.Delete();
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (var sub in new DirectoryInfo(directory).EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length))
        {
            try
            {
                sub.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // ainda tem arquivo em uso dentro
            }
        }

        return deleted;
    }
}
