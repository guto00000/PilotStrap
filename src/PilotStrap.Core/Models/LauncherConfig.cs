namespace PilotStrap.Core.Models;

public sealed class LauncherConfig
{
    public GraphicsPreset SelectedPreset { get; set; } = GraphicsPreset.Performance;
    public int TargetFps { get; set; } = 240;
    public bool EnableDiscordRichPresence { get; set; } = true;

    /// <summary>Mostrar a cidade do servidor: manda o IP do servidor do jogo ao ipinfo.io. O nome antigo fica por causa do launcher.json salvo.</summary>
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

    /// <summary>FreeStyle: avisa de servidor longe e de programa pesando na CPU durante o jogo. A Leagues ignora.</summary>
    public bool ZeroMsMode { get; set; } = true;

    /// <summary>FreeStyle: mostra no canto da tela em qual servidor o jogador está entrando. A Leagues ignora.</summary>
    public bool ShowServerNotice { get; set; } = true;

    /// <summary>FreeStyle: baixa a versão nova do Roblox antes do clique em Jogar. A Leagues ignora.</summary>
    public bool PredownloadRoblox { get; set; } = true;

    private List<GameFlagProfile> _gameFlagProfiles = new();

    /// <summary>FreeStyle: jogos que abrem com um perfil de flags no lugar das flags de sempre. A Leagues ignora.</summary>
    public List<GameFlagProfile> GameFlagProfiles
    {
        get => _gameFlagProfiles;
        set => _gameFlagProfiles = value ?? new();
    }

    public Dictionary<string, string> UserCustomFlags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record GameFlagProfile(long PlaceId, string GameName, string Profile);
