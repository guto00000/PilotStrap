using PilotStrap.Core.Models;

namespace PilotStrap.Core.Configuration;

public interface IEditionPolicy
{
    EditionKind Edition { get; }
    string EditionDisplayName { get; }
    string IsolatedFolderName { get; }
    int MaxAllowedFps { get; }
    bool IsStrictLeagueMode { get; }

    SanitizationReport SanitizeAndPersist(
        IsolatedEnvironment environment,
        LauncherConfig config,
        IDictionary<string, string>? requestedFlags = null);
}
