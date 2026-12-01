using System.IO;
using PilotStrap.Core.Configuration;

namespace PilotStrap.Leagues.Security;

/// <summary>
/// Trava hard-coded da Leagues contra pós-processamento / DLLs proxy (ReShade e similares).
/// A Leagues nunca baixa, instala ou carrega nada disso; este guard ainda varre todas as pastas
/// de versão (%localappdata%\PilotStrapLeagues\Versions\*) e apaga qualquer arquivo desse tipo
/// que alguém tenha colocado manualmente, registrando tudo no AuditReport.json.
/// Roda dentro de <see cref="LeaguesHardcodedPolicy.SanitizeAndPersist"/>: na inicialização,
/// depois de cada instalação de versão e imediatamente antes do launch.
/// </summary>
public static class LeaguesClientIntegrityGuard
{
    /// <summary>DLLs que o Roblox não distribui e que, na pasta do cliente, seriam carregadas como proxy.</summary>
    public static readonly IReadOnlyList<string> ForbiddenProxyDlls = new[]
    {
        "dxgi.dll",
        "d3d9.dll",
        "d3d10.dll",
        "d3d11.dll",
        "d3d12.dll",
        "dinput8.dll",
        "opengl32.dll",
        "ReShade64.dll",
        "ReShade32.dll"
    };

    public static readonly IReadOnlyList<string> ForbiddenFiles = new[]
    {
        "ReShade.ini",
        "ReShade.log",
        "ReShadePreset.ini",
        ".pilotstrap-reshade"
    };

    public static readonly IReadOnlyList<string> ForbiddenDirectories = new[]
    {
        "reshade-shaders"
    };

    /// <summary>Remove os módulos proibidos de todas as versões. Retorna o que foi removido (caminhos).</summary>
    public static IReadOnlyList<string> EnforceCleanVersions(IsolatedEnvironment environment)
    {
        var removed = new List<string>();
        if (!Directory.Exists(environment.VersionsDirectory))
        {
            return removed;
        }

        foreach (var versionDir in Directory.GetDirectories(environment.VersionsDirectory))
        {
            foreach (var path in FindForbiddenModules(versionDir))
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, recursive: true);
                        removed.Add(path + Path.DirectorySeparatorChar);
                    }
                    else
                    {
                        File.SetAttributes(path, FileAttributes.Normal);
                        File.Delete(path);
                        removed.Add(path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Arquivo em uso (ex.: um cliente aberto). Fica registrado e o launch é bloqueado
                    // por EnsureLaunchAllowed até que ele possa ser removido.
                    removed.Add($"EM USO (não removido): {path}");
                }
            }
        }

        return removed;
    }

    /// <summary>Lista os arquivos/pastas proibidos presentes numa pasta de versão.</summary>
    public static IReadOnlyList<string> FindForbiddenModules(string versionDirectory)
    {
        var found = new List<string>();
        if (!Directory.Exists(versionDirectory))
        {
            return found;
        }

        foreach (var name in ForbiddenProxyDlls.Concat(ForbiddenFiles))
        {
            var path = Path.Combine(versionDirectory, name);
            if (File.Exists(path))
            {
                found.Add(path);
            }
        }

        foreach (var name in ForbiddenDirectories)
        {
            var path = Path.Combine(versionDirectory, name);
            if (Directory.Exists(path))
            {
                found.Add(path);
            }
        }

        return found;
    }

    /// <summary>
    /// Gancho de pré-launch da Leagues: limpa de novo e recusa abrir o Roblox se qualquer módulo
    /// proibido continuar na pasta da versão.
    /// </summary>
    public static Task EnsureLaunchAllowedAsync(IsolatedEnvironment environment, string versionDirectory)
    {
        EnforceCleanVersions(environment);
        var remaining = FindForbiddenModules(versionDirectory);
        if (remaining.Count > 0)
        {
            throw new InvalidOperationException(
                "Launch bloqueado pela política Leagues: módulos não permitidos na pasta do cliente ("
                + string.Join(", ", remaining.Select(Path.GetFileName)) + ").");
        }

        return Task.CompletedTask;
    }
}
