using PilotStrap.Core.Models;

namespace PilotStrap.Core.Configuration;

public static class PresetProfiles
{
    public static Dictionary<string, string> GetPresetFlags(GraphicsPreset preset)
    {
        return preset switch
        {
            GraphicsPreset.Performance => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FFlagDebugGraphicsPreferD3D11"] = "True",
                ["FFlagDebugGraphicsDisableDirect3D11"] = "False",
                ["FFlagDebugGraphicsPreferVulkan"] = "False",
                ["FFlagDisablePostFx"] = "True",
                ["FIntRenderShadowIntensity"] = "0",
                ["DFFlagDebugPauseVoxelizer"] = "True",
                ["FIntFRMMinGrassDistance"] = "0",
                ["FIntFRMMaxGrassDistance"] = "0",
                ["FIntRenderGrassDetailStrands"] = "0",
                ["DFFlagTextureQualityOverrideEnabled"] = "True",
                ["DFIntTextureQualityOverride"] = "1",
                ["FIntDebugForceMSAASamples"] = "0",
                ["DFIntCSGLevelOfDetailSwitchingDistance"] = "250",
                ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "500",
                ["FFlagHandleAltEnterFullscreenManually"] = "False",
                ["DFIntConnectionMTUSize"] = "1492"
            },
            GraphicsPreset.Cinema1 => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FFlagDebugGraphicsPreferD3D11"] = "True",
                ["FFlagDisablePostFx"] = "False",
                ["FIntRenderShadowIntensity"] = "50",
                ["FFlagNewLightAttenuation"] = "True",
                ["DFFlagDebugPauseVoxelizer"] = "False",
                ["DFFlagTextureQualityOverrideEnabled"] = "True",
                ["DFIntTextureQualityOverride"] = "2",
                ["FIntDebugForceMSAASamples"] = "2",
                ["DFIntDebugFRMQualityLevelOverride"] = "16",
                ["FIntFRMMinGrassDistance"] = "100",
                ["FIntFRMMaxGrassDistance"] = "300",
                ["FFlagHandleAltEnterFullscreenManually"] = "False",
                ["DFIntConnectionMTUSize"] = "1492"
            },
            GraphicsPreset.Cinema2 => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FFlagDebugGraphicsPreferD3D11"] = "True",
                ["FFlagDisablePostFx"] = "False",
                ["FFlagRenderGPUShaderEffects"] = "True",
                ["FFlagNewLightAttenuation"] = "True",
                ["FFlagDebugForceFutureIsBrightPhase3"] = "True",
                ["FIntRenderShadowIntensity"] = "100",
                ["FIntRenderShadowmapBias"] = "75",
                ["DFFlagTextureQualityOverrideEnabled"] = "True",
                ["DFIntTextureQualityOverride"] = "3",
                ["FIntDebugForceMSAASamples"] = "4",
                ["DFIntDebugFRMQualityLevelOverride"] = "21",
                ["DFIntCSGLevelOfDetailSwitchingDistance"] = "1000",
                ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "2000",
                ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "3000",
                ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "4000",
                ["FIntFRMMinGrassDistance"] = "250",
                ["FIntFRMMaxGrassDistance"] = "600",
                ["FFlagHandleAltEnterFullscreenManually"] = "False",
                ["DFIntConnectionMTUSize"] = "1492"
            },
            _ => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };
    }

    public static string GetPresetDisplayName(GraphicsPreset preset) => preset switch
    {
        GraphicsPreset.Performance => "Modo Performance (Competitivo)",
        GraphicsPreset.Cinema1 => "Modo Cinema 1 (Leve / Fluido)",
        GraphicsPreset.Cinema2 => "Modo Cinema 2 (Ultra / Visual)",
        _ => preset.ToString()
    };
}
