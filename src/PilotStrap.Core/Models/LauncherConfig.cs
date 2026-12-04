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

    /// <summary>Application ID do seu app no Discord (o nome dele aparece como "Jogando &lt;nome&gt;").</summary>
    public string? DiscordApplicationId { get; set; }

    /// <summary>Botão "Entrar no Servidor" no Discord (padrão: sim). Só o FreeStyle mostra a opção.</summary>
    public bool DiscordShowJoinButton { get; set; } = true;

    /// <summary>Mostrar qual jogo está aberto no Discord (padrão: sim). Desligado: só "Roblox", sem ícone nem botões.</summary>
    public bool DiscordShowGame { get; set; } = true;
    /// <summary>FreeStyle: apaga logs do Roblox com mais de N dias ao abrir o jogo (0 = nunca). A Leagues ignora.</summary>
    public int RobloxLogRetentionDays { get; set; }

    /// <summary>Apagar %TEMP%\Roblox antes de cada launch (FreeStyle).</summary>
    public bool ClearRobloxTempBeforeLaunch { get; set; }

    public Dictionary<string, string> UserCustomFlags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
