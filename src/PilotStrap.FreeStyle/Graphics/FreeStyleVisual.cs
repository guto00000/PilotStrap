using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;

namespace PilotStrap.FreeStyle.Graphics;

/// <summary>Visuais do FreeStyle (só o FreeStyle usa; a Leagues tem os próprios presets travados).</summary>
public enum FreeStyleVisualPreset
{
    Performance,
    Balanced,
    Cinema,

    /// <summary>Cinema no máximo + recursos RTX do driver NVIDIA (DLDSR na hora do launch).</summary>
    CinemaPlus
}

/// <summary>Escolhas visuais do FreeStyle (arquivo próprio: Config\visual.json da pasta isolada).</summary>
public sealed class FreeStyleVisualSettings
{
    public FreeStyleVisualPreset Preset { get; set; } = FreeStyleVisualPreset.Balanced;

    /// <summary>No Cinema ++, troca a resolução do Windows para a resolução DLDSR enquanto o Roblox estiver aberto.</summary>
    public bool UseDldsr { get; set; } = true;
    public int DldsrWidth { get; set; }
    public int DldsrHeight { get; set; }
}

public static class FreeStyleVisualProfiles
{
    /// <summary>
    /// FastFlags que o cliente do Roblox ainda aceita localmente (lista oficial "DFStringAllowedPublicFlags",
    /// publicada em clientsettingscdn.roblox.com). Qualquer outra flag é ignorada pelo jogo, então os presets
    /// do FreeStyle só usam estas.
    /// </summary>
    public static readonly IReadOnlySet<string> RobloxAllowedFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "DFFlagDebugPauseVoxelizer",
        "DFFlagDisableDPIScale",
        "DFFlagTextureQualityOverrideEnabled",
        "DFIntCSGLevelOfDetailSwitchingDistance",
        "DFIntCSGLevelOfDetailSwitchingDistanceL12",
        "DFIntCSGLevelOfDetailSwitchingDistanceL23",
        "DFIntCSGLevelOfDetailSwitchingDistanceL34",
        "DFIntDebugFRMQualityLevelOverride",
        "DFIntTextureQualityOverride",
        "FFlagDebugGraphicsPreferD3D11",
        "FFlagDebugGraphicsPreferOpenGL",
        "FFlagDebugGraphicsPreferVulkan",
        "FFlagDebugSkyGray",
        "FFlagHandleAltEnterFullscreenManually",
        "FIntDebugForceMSAASamples",
        "FIntFRMMaxGrassDistance",
        "FIntFRMMinGrassDistance",
        "FIntGrassMovementReducedMotionFactor"
    };

    /// <summary>Flag de FPS: o Roblox ignora, mas fica no arquivo para ficar igual ao limite do menu.</summary>
    public const string FpsFlag = "DFIntTaskSchedulerTargetFps";

    public static Dictionary<string, string> GetFlags(FreeStyleVisualPreset preset) => preset switch
    {
        FreeStyleVisualPreset.Performance => new(StringComparer.OrdinalIgnoreCase)
        {
            ["FFlagDebugGraphicsPreferD3D11"] = "True",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "0",
            ["FIntDebugForceMSAASamples"] = "0",
            ["DFIntDebugFRMQualityLevelOverride"] = "1",
            ["DFFlagDebugPauseVoxelizer"] = "True",
            ["FIntFRMMinGrassDistance"] = "0",
            ["FIntFRMMaxGrassDistance"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "0"
        },
        FreeStyleVisualPreset.Balanced => new(StringComparer.OrdinalIgnoreCase)
        {
            ["FFlagDebugGraphicsPreferD3D11"] = "True",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "2",
            ["FIntDebugForceMSAASamples"] = "2",
            ["DFIntDebugFRMQualityLevelOverride"] = "14",
            ["FIntFRMMinGrassDistance"] = "100",
            ["FIntFRMMaxGrassDistance"] = "300"
        },
        FreeStyleVisualPreset.Cinema or FreeStyleVisualPreset.CinemaPlus => new(StringComparer.OrdinalIgnoreCase)
        {
            ["FFlagDebugGraphicsPreferD3D11"] = "True",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "3",
            ["FIntDebugForceMSAASamples"] = preset == FreeStyleVisualPreset.CinemaPlus ? "8" : "4",
            ["DFIntDebugFRMQualityLevelOverride"] = "21",
            ["DFFlagDebugPauseVoxelizer"] = "False",
            ["FIntFRMMinGrassDistance"] = "250",
            ["FIntFRMMaxGrassDistance"] = "600",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "1000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "2000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "3000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "4000"
        },
        _ => new(StringComparer.OrdinalIgnoreCase)
    };

    /// <summary>Qualidade gráfica do menu do Roblox que o visual pede (null = não mexe na do jogador).</summary>
    public static int? MenuQualityLevel(FreeStyleVisualPreset preset) =>
        preset is FreeStyleVisualPreset.Cinema or FreeStyleVisualPreset.CinemaPlus ? 10 : null;

    public static string DisplayName(FreeStyleVisualPreset preset) => preset switch
    {
        FreeStyleVisualPreset.Performance => "Performance",
        FreeStyleVisualPreset.Cinema => "Cinema",
        FreeStyleVisualPreset.CinemaPlus => "Cinema ++ (RTX)",
        _ => "Equilibrado"
    };

    /// <summary>Equivalente no enum compartilhado (só para exibição/compatibilidade do launcher.json).</summary>
    public static GraphicsPreset ToCorePreset(FreeStyleVisualPreset preset) => preset switch
    {
        FreeStyleVisualPreset.Performance => GraphicsPreset.Performance,
        FreeStyleVisualPreset.Balanced => GraphicsPreset.Cinema1,
        _ => GraphicsPreset.Cinema2
    };

    public static FreeStyleVisualPreset FromCorePreset(GraphicsPreset preset) => preset switch
    {
        GraphicsPreset.Performance => FreeStyleVisualPreset.Performance,
        GraphicsPreset.Cinema2 => FreeStyleVisualPreset.Cinema,
        _ => FreeStyleVisualPreset.Balanced
    };

    public static string SettingsPath(IsolatedEnvironment env) => Path.Combine(env.ConfigDirectory, "visual.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Carrega; na primeira vez herda o preset antigo do launcher.json.</summary>
    public static FreeStyleVisualSettings Load(IsolatedEnvironment env, GraphicsPreset? legacyPreset = null)
    {
        try
        {
            var path = SettingsPath(env);
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<FreeStyleVisualSettings>(File.ReadAllText(path)) ?? new FreeStyleVisualSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return new FreeStyleVisualSettings
        {
            Preset = legacyPreset is { } p ? FromCorePreset(p) : FreeStyleVisualPreset.Balanced
        };
    }

    public static void Save(IsolatedEnvironment env, FreeStyleVisualSettings settings)
    {
        env.EnsureDirectories();
        File.WriteAllText(SettingsPath(env), JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Ajusta a qualidade gráfica do menu do Roblox (GlobalBasicSettings_13.xml): SavedQualityLevel (1-10) e
    /// GraphicsQualityLevel (1-21). Faz backup .bak na primeira vez, como o limite de FPS.
    /// </summary>
    public static bool TrySetMenuQuality(int savedQualityLevel, string? globalBasicSettingsPath = null)
    {
        var path = globalBasicSettingsPath ?? GlobalBasicSettingsModifier.DefaultSettingsPath;
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var backup = path + ".bak";
            if (!File.Exists(backup))
            {
                File.Copy(path, backup);
            }

            var level = Math.Clamp(savedQualityLevel, 1, 10);
            var doc = XDocument.Load(path);
            var saved = doc.Descendants("token").FirstOrDefault(e => (string?)e.Attribute("name") == "SavedQualityLevel");
            var graphics = doc.Descendants("int").FirstOrDefault(e => (string?)e.Attribute("name") == "GraphicsQualityLevel");
            if (saved is null && graphics is null)
            {
                return false;
            }

            if (saved is not null)
            {
                saved.Value = level.ToString();
            }

            if (graphics is not null)
            {
                graphics.Value = Math.Min(21, level * 2 + 1).ToString();
            }

            doc.Save(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return false;
        }
    }
}
