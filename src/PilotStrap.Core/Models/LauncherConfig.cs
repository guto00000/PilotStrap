namespace PilotStrap.Core.Models;

public sealed class LauncherConfig
{
    public GraphicsPreset SelectedPreset { get; set; } = GraphicsPreset.Performance;
    public int TargetFps { get; set; } = 240;
    public bool EnableDiscordRichPresence { get; set; } = true;
    public bool EnableServerRegionTelemetry { get; set; } = true;
    public bool SyncGlobalBasicSettingsFps { get; set; } = true;
    public string? CustomFontFileName { get; set; }
    public string? CustomCursorFileName { get; set; }
    public string? InstalledVersionHash { get; set; }
    public Dictionary<string, string> UserCustomFlags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
