using System.IO;
using System.Text.Json;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Configuration;

public static class ClientAppSettingsManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static LauncherConfig LoadConfig(IsolatedEnvironment env)
    {
        if (!File.Exists(env.ConfigFilePath))
        {
            return new LauncherConfig();
        }

        try
        {
            var json = File.ReadAllText(env.ConfigFilePath);
            return JsonSerializer.Deserialize<LauncherConfig>(json, JsonOptions) ?? new LauncherConfig();
        }
        catch
        {
            return new LauncherConfig();
        }
    }

    public static void SaveConfig(IsolatedEnvironment env, LauncherConfig config)
    {
        env.EnsureDirectories();
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(env.ConfigFilePath, json);
    }

    public static Dictionary<string, string> ReadRawFlags(string path, out bool wasCorrupted)
    {
        wasCorrupted = false;
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var raw = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                wasCorrupted = true;
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.True => "True",
                    JsonValueKind.False => "False",
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    _ => prop.Value.ToString()
                };
            }

            return dict;
        }
        catch
        {
            wasCorrupted = true;
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static string WriteFlagsToAllTargets(IsolatedEnvironment env, IDictionary<string, string> flags)
    {
        var sorted = new SortedDictionary<string, string>(flags, StringComparer.OrdinalIgnoreCase);
        var json = JsonSerializer.Serialize(sorted, JsonOptions);

        foreach (var target in env.EnumerateAllClientAppSettingsTargets())
        {
            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(target, json);
        }

        return json;
    }

    public static string SerializeFlags(IDictionary<string, string> flags)
    {
        var sorted = new SortedDictionary<string, string>(flags, StringComparer.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(sorted, JsonOptions);
    }
}
