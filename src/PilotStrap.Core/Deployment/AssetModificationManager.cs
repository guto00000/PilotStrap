using System.IO;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;

namespace PilotStrap.Core.Deployment;

public static class AssetModificationManager
{
    public static void ApplyModifications(IsolatedEnvironment env, string versionDir, LauncherConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.CustomFontFileName))
        {
            var srcFont = Path.Combine(env.ModificationsDirectory, config.CustomFontFileName);
            var fontsDir = Path.Combine(versionDir, "content", "fonts");
            if (File.Exists(srcFont) && Directory.Exists(fontsDir))
            {
                var targetFont = Path.Combine(fontsDir, "BuilderSans-Regular.otf");
                File.Copy(srcFont, targetFont, overwrite: true);
            }
        }

        if (!string.IsNullOrWhiteSpace(config.CustomCursorFileName))
        {
            var srcCursor = Path.Combine(env.ModificationsDirectory, config.CustomCursorFileName);
            var cursorDir = Path.Combine(versionDir, "content", "textures", "Cursors", "KeyboardMouse");
            if (File.Exists(srcCursor) && Directory.Exists(cursorDir))
            {
                File.Copy(srcCursor, Path.Combine(cursorDir, "ArrowCursor.png"), overwrite: true);
                File.Copy(srcCursor, Path.Combine(cursorDir, "ArrowFarCursor.png"), overwrite: true);
            }
        }
    }
}
