using System.Windows;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Leagues.Security;

namespace PilotStrap.Leagues;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var policy = new LeaguesHardcodedPolicy();
        var env = new IsolatedEnvironment(policy.IsolatedFolderName);
        var config = ClientAppSettingsManager.LoadConfig(env);

        // Sanitização obrigatória na inicialização antes de qualquer ação.
        var report = policy.SanitizeAndPersist(env, config);

        if (e.Args.Any(a => string.Equals(a, "--audit", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(a, "--sanitize-only", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(0);
            return;
        }

        var uriArg = e.Args.FirstOrDefault(a => a.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(uriArg) || e.Args.Any(a => string.Equals(a, "--play", StringComparison.OrdinalIgnoreCase)))
        {
            await RobloxBootstrapperRunner.LaunchAsync(env, policy, config, uriArg);
            Shutdown(0);
            return;
        }

        var window = new MainWindow(env, policy, config, report);
        window.Show();
    }
}
