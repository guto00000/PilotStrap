using PilotStrap.Core.Models;

namespace PilotStrap.Core.Configuration;

public static class FastFlagCatalog
{
    public static IReadOnlyList<FastFlagDefinition> All { get; } = new List<FastFlagDefinition>
    {
        new("DFIntTaskSchedulerTargetFps", FastFlagCategory.PerformanceFps, "int", "240",
            "Define o teto de FPS do agendador. Travado em <= 240 no Leagues; 300+ no FreeStyle.", true),
        new("DFIntMaxFrameBufferSize", FastFlagCategory.PerformanceFps, "int", "10",
            "Controla o tamanho máximo do buffer de quadros. Travado em 10 no Leagues.", true),
        new("FFlagDebugGraphicsPreferD3D11", FastFlagCategory.PerformanceFps, "bool", "True",
            "Força o backend DirectX 11 para menor latência e estabilidade em GPUs modernas.", true),
        new("FFlagDebugGraphicsPreferVulkan", FastFlagCategory.PerformanceFps, "bool", "False",
            "Seleciona o renderizador Vulkan como alternativa ao DirectX 11.", true),
        new("DFFlagDebugPauseVoxelizer", FastFlagCategory.PerformanceFps, "bool", "True",
            "Reduz atualizações de voxelização de luz dinâmica para ganhar estabilidade de frametime.", true),
        new("FIntFRMMinGrassDistance", FastFlagCategory.PerformanceFps, "int", "0",
            "Distância mínima de renderização de grama.", true),
        new("FIntFRMMaxGrassDistance", FastFlagCategory.PerformanceFps, "int", "0",
            "Distância máxima de renderização de grama.", true),
        new("FIntRenderGrassDetailStrands", FastFlagCategory.PerformanceFps, "int", "0",
            "Quantidade de fios de grama detalhados (0 desativa para clareza competitiva).", true),

        new("FFlagDisablePostFx", FastFlagCategory.GraphicsCinema, "bool", "True",
            "Desativa efeitos de pós-processamento (bloom, blur) para máxima clareza no campo.", true),
        new("FIntRenderShadowIntensity", FastFlagCategory.GraphicsCinema, "int", "0",
            "Intensidade das sombras (0 remove sombras pesadas; 50-100 para Cinema).", true),
        new("FFlagRenderGPUShaderEffects", FastFlagCategory.GraphicsCinema, "bool", "True",
            "Ativa efeitos de shader na GPU para o modo Cinema.", true),
        new("FFlagNewLightAttenuation", FastFlagCategory.GraphicsCinema, "bool", "True",
            "Melhora a atenuação de luz e suavidade de iluminação.", true),
        new("FFlagDebugForceFutureIsBrightPhase3", FastFlagCategory.GraphicsCinema, "bool", "True",
            "Ativa iluminação Future Is Bright Phase 3 (Cinema 2).", true),
        new("DFFlagTextureQualityOverrideEnabled", FastFlagCategory.GraphicsCinema, "bool", "True",
            "Habilita substituição manual da qualidade de texturas.", true),
        new("DFIntTextureQualityOverride", FastFlagCategory.GraphicsCinema, "int", "1",
            "Nível de qualidade de textura (0 = mínimo, 1 = competitivo, 3 = máximo).", true),
        new("FIntDebugForceMSAASamples", FastFlagCategory.GraphicsCinema, "int", "0",
            "Amostras de antialiasing MSAA (0, 2, 4).", true),
        new("DFIntDebugFRMQualityLevelOverride", FastFlagCategory.GraphicsCinema, "int", "21",
            "Força o nível de qualidade do FidelityFX/FRM (1 a 21).", true),
        new("FFlagDebugSkyGray", FastFlagCategory.GraphicsCinema, "bool", "False",
            "Substitui o céu por cinza neutro (ajuste visual casual).", false, FreeStyleOnly: true),

        new("DFIntConnectionMTUSize", FastFlagCategory.NetworkStability, "int", "1492",
            "Tamanho padrão de MTU da conexão. Travado em 1492 no Leagues.", true),
        new("DFIntCSGLevelOfDetailSwitchingDistance", FastFlagCategory.NetworkStability, "int", "250",
            "Distância de troca de LOD para malhas CSG (L0).", true),
        new("DFIntCSGLevelOfDetailSwitchingDistanceL12", FastFlagCategory.NetworkStability, "int", "500",
            "Distância de troca de LOD para malhas CSG (L1-L2).", true),

        new("FFlagHandleAltEnterFullscreenManually", FastFlagCategory.Interface, "bool", "False",
            "Permite alternar tela cheia nativa via Alt+Enter sem bordas.", true),
        new("DFFlagDisableDPIScale", FastFlagCategory.Interface, "bool", "True",
            "Desativa escala automática de DPI do Windows para nitidez nativa 1:1.", true)
    };
}
