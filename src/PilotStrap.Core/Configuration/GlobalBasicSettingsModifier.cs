using System.IO;
using System.Xml.Linq;

namespace PilotStrap.Core.Configuration;

public static class GlobalBasicSettingsModifier
{
    public static string DefaultSettingsPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox",
            "GlobalBasicSettings_13.xml");

    public static bool TrySetFramerateCap(int targetFps, string? customXmlPath = null)
    {
        var path = string.IsNullOrWhiteSpace(customXmlPath) ? DefaultSettingsPath : customXmlPath;
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var backupPath = path + ".bak";
            if (!File.Exists(backupPath))
            {
                File.Copy(path, backupPath, overwrite: false);
            }

            var doc = XDocument.Load(path);
            var framerateNode = doc.Descendants("int")
                .FirstOrDefault(e => string.Equals(e.Attribute("name")?.Value, "FramerateCap", StringComparison.OrdinalIgnoreCase));

            if (framerateNode is null)
            {
                return false;
            }

            framerateNode.Value = targetFps.ToString();
            doc.Save(path);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
