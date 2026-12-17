using System.IO;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>Outro launcher com flags neste PC.</summary>
public sealed record OtherLauncher(string Name, string FlagsPath);

/// <summary>Acha as flags de launchers da família Bloxstrap. Só lê; quem valida é o <see cref="CustomFlagEditor.Import"/>.</summary>
public static class OtherLaunchers
{
    private const int MaxBytes = 1024 * 1024;
    private static readonly string[] Names = ["Bloxstrap", "Corestrap", "Fishstrap", "Froststrap", "Voidstrap"];

    public static IReadOnlyList<OtherLauncher> Find(string localAppData) => Names
        .Select(name => new OtherLauncher(name, Path.Combine(localAppData, name, "Modifications", "ClientSettings", "ClientAppSettings.json")))
        .Where(l => new FileInfo(l.FlagsPath) is { Exists: true, Length: > 2 and <= MaxBytes }) // "{}" = sem flags
        .ToList();
}
