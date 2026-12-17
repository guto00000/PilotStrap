using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.FreeStyle.ReShade;
using PilotStrap.FreeStyle.Play;
using PilotStrap.Leagues.Security;
using UC = PilotStrap.FreeStyle.Updates.FreeStyleUpdateChecker;

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"FALHA DE ASSERÇÃO: {message}");
    }
}

var tempBase = Path.Combine(Path.GetTempPath(), "PilotStrapTests_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempBase);

try
{
    var leaguesPolicy = new LeaguesHardcodedPolicy();
    var freeStylePolicy = new FreeStyleEditionPolicy();

    var leaguesEnv = new IsolatedEnvironment(leaguesPolicy.IsolatedFolderName, tempBase);
    var freeEnv = new IsolatedEnvironment(freeStylePolicy.IsolatedFolderName, tempBase);

    // 1. Isolamento de diretórios
    Assert(!string.Equals(leaguesEnv.RootDirectory, freeEnv.RootDirectory, StringComparison.OrdinalIgnoreCase),
        "Leagues e FreeStyle devem usar diretórios raiz distintos.");

    // 2. Adulteração manual no ClientAppSettings.json do Leagues
    var tampered = new Dictionary<string, string>
    {
        ["DFIntTaskSchedulerTargetFps"] = "999",
        ["DFIntMaxFrameBufferSize"] = "1",
        ["DFIntConnectionMTUSize"] = "576",
        ["FFlagHumanoidBypassTest"] = "True",
        ["DFIntWorldstepRate"] = "120",
        ["FFlagTimestepOverride"] = "True",
        ["DFIntSubstepCount"] = "4",
        ["FFlagDataSenderThrottle"] = "False",
        ["FFlagReplicatorDelay"] = "True",
        ["FFlagCollisionDisabled"] = "True",
        ["DFIntHipheightScale"] = "5",
        ["FFlagVelocityBoost"] = "True",
        ["DFIntAltitudeLimit"] = "999",
        ["FFlagFreefallBypass"] = "True"
    };
    File.WriteAllText(leaguesEnv.StagingClientAppSettingsPath, JsonSerializer.Serialize(tampered));

    var leagueConfig = new LauncherConfig { SelectedPreset = GraphicsPreset.Performance, TargetFps = 240 };
    var report = leaguesPolicy.SanitizeAndPersist(leaguesEnv, leagueConfig);

    Assert(report.EffectiveTargetFps == 240, "FPS no Leagues deve ser travado em 240.");
    Assert(report.EffectiveFrameBufferSize == "10", "FrameBuffer no Leagues deve ser travado em 10.");
    Assert(report.EffectiveMtuSize == "1492", "MTU no Leagues deve ser travado em 1492.");
    Assert(report.RemovedBlacklistedFlags.Count == 11, $"Todas as 11 flags proibidas devem ser removidas (removidas: {report.RemovedBlacklistedFlags.Count}).");

    // 3. Teste de FPS <= 0 (tentativa de FPS infinito)
    File.WriteAllText(leaguesEnv.StagingClientAppSettingsPath, """{"DFIntTaskSchedulerTargetFps":"0"}""");
    var zeroFpsReport = leaguesPolicy.SanitizeAndPersist(leaguesEnv, leagueConfig);
    Assert(zeroFpsReport.EffectiveTargetFps == 240, "FPS 0 no Leagues deve ser sobrescrito para 240.");

    // 4. Recuperação de JSON corrompido
    File.WriteAllText(leaguesEnv.StagingClientAppSettingsPath, "{ invalid json !!!");
    var corruptReport = leaguesPolicy.SanitizeAndPersist(leaguesEnv, leagueConfig);
    Assert(corruptReport.CorruptedJsonReset, "JSON corrompido deve acionar reset seguro.");
    Assert(corruptReport.EffectiveTargetFps == 240, "Reset de JSON corrompido deve restaurar FPS 240.");

    // 5. FreeStyle 300+ FPS sem afetar Leagues
    var freeConfig = new LauncherConfig { SelectedPreset = GraphicsPreset.Cinema2, TargetFps = 360 };
    var freeReport = freeStylePolicy.SanitizeAndPersist(freeEnv, freeConfig);
    Assert(freeReport.EffectiveTargetFps == 360, "FreeStyle deve permitir 360 FPS (300+ Hz).");

    // 6. Validação dos 3 presets
    Assert(PresetProfiles.GetPresetFlags(GraphicsPreset.Performance)["FFlagDisablePostFx"] == "True", "Performance deve desativar PostFx.");
    Assert(PresetProfiles.GetPresetFlags(GraphicsPreset.Cinema1)["FIntRenderShadowIntensity"] == "50", "Cinema 1 deve usar sombra 50.");
    Assert(PresetProfiles.GetPresetFlags(GraphicsPreset.Cinema2)["DFIntTextureQualityOverride"] == "3", "Cinema 2 deve usar textura 3.");

    // 7. Scanner estático de segurança (sem APIs de memória/injeção)
    var srcRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
    if (Directory.Exists(srcRoot))
    {
        var forbiddenTokens = new[] { "WriteProcessMemory", "VirtualAllocEx", "CreateRemoteThread", "ROBLOX_singletonMutex" };
        foreach (var csFile in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(csFile);
            foreach (var token in forbiddenTokens)
            {
                Assert(!content.Contains(token, StringComparison.OrdinalIgnoreCase),
                    $"Token proibido '{token}' encontrado em {csFile}");
            }
        }
    }

    // 8. Nomes dos binários, Discord RPC, Ícones e Marca d'Água/Selo
    Assert(typeof(LeaguesHardcodedPolicy).Assembly.GetName().Name == "PilotStrap-Leagues",
        "AssemblyName do Leagues deve ser PilotStrap-Leagues.");
    Assert(typeof(FreeStyleEditionPolicy).Assembly.GetName().Name == "PilotStrap-FreeStyle",
        "AssemblyName do FreeStyle deve ser PilotStrap-FreeStyle.");

    var leagueRpc = DiscordRichPresencePipe.GetPresenceForEdition(EditionKind.Leagues);
    Assert(leagueRpc.State == "Jogando via PilotStrap (LEAGUE)", "Discord RPC State do Leagues incorreto.");
    Assert(leagueRpc.Details == "Leagues Edition | 240 FPS Cap", "Discord RPC Details do Leagues incorreto.");

    var freeRpc = DiscordRichPresencePipe.GetPresenceForEdition(EditionKind.FreeStyle);
    Assert(freeRpc.State == "Jogando via PilotStrap (FREESTYLE)", "Discord RPC State do FreeStyle incorreto.");
    Assert(freeRpc.Details == "FREESTYLE EDITION - NOT FOR ANY SERIUS GAME TYPE", "Discord RPC Details do FreeStyle incorreto.");

    if (Directory.Exists(srcRoot))
    {
        var leagueIco = Path.Combine(srcRoot, "PilotStrap.Leagues", "Assets", "leagues.ico");
        var freeIco = Path.Combine(srcRoot, "PilotStrap.FreeStyle", "Assets", "freestyle.ico");
        Assert(File.Exists(leagueIco) && File.Exists(freeIco), "Ícones .ico de ambas as edições devem existir.");
        var leagueIcoBytes = File.ReadAllBytes(leagueIco);
        var freeIcoBytes = File.ReadAllBytes(freeIco);
        Assert(leagueIcoBytes.Length > 22 && leagueIcoBytes[0] == 0 && leagueIcoBytes[1] == 0 && leagueIcoBytes[2] == 1 && leagueIcoBytes[3] == 0,
            "leagues.ico deve ter cabeçalho ICO válido.");
        Assert(freeIcoBytes.Length > 22 && freeIcoBytes[0] == 0 && freeIcoBytes[1] == 0 && freeIcoBytes[2] == 1 && freeIcoBytes[3] == 0,
            "freestyle.ico deve ter cabeçalho ICO válido.");
        Assert(!SHA256.HashData(leagueIcoBytes).SequenceEqual(SHA256.HashData(freeIcoBytes)),
            "Ícones leagues.ico e freestyle.ico devem ser distintos.");

        var leagueXaml = File.ReadAllText(Path.Combine(srcRoot, "PilotStrap.Leagues", "MainWindow.xaml"));
        var freeXaml = File.ReadAllText(Path.Combine(srcRoot, "PilotStrap.FreeStyle", "MainWindow.xaml"));
        Assert(leagueXaml.Contains("PilotStrap — LEAGUES EDITION"), "Título da janela Leagues ausente.");
        Assert(leagueXaml.Contains("LEAGUES EDITION — PC CHECK COMPLIANT (240 FPS CAP)"), "Selo verde Leagues ausente.");
        Assert(freeXaml.Contains("PilotStrap — FREESTYLE EDITION"), "Título da janela FreeStyle ausente.");
        Assert(freeXaml.Contains("FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE"), "Marca d'água FreeStyle ausente.");

        var repoRoot = Path.GetFullPath(Path.Combine(srcRoot, ".."));
        var rootLogo = Path.Combine(repoRoot, "assets", "logo.png");
        var coreLogo = Path.Combine(srcRoot, "PilotStrap.Core", "Assets", "logo.png");
        Assert(File.Exists(rootLogo) && File.Exists(coreLogo), "Logo oficial PNG deve existir em assets/logo.png e PilotStrap.Core/Assets/logo.png.");
        var logoBytes = File.ReadAllBytes(rootLogo);
        Assert(logoBytes.Length > 8 && logoBytes[0] == 0x89 && logoBytes[1] == 0x50 && logoBytes[2] == 0x4E && logoBytes[3] == 0x47,
            "assets/logo.png deve ter assinatura PNG válida.");
    }

    // 9. Teste de extração segura de .zip com caminhos relativos (../, / e ZipSlip)
    var zipTarget = Path.Combine(tempBase, "zip_extract_test");
    using (var ms = new MemoryStream())
    {
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            static void AddEntry(ZipArchive arch, string name, string content)
            {
                var entry = arch.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }

            AddEntry(archive, "../WebView2Loader.dll", "webview2-ok");
            AddEntry(archive, "/sub/slash_file.dll", "slash-ok");
            AddEntry(archive, "\\back\\sub2\\shader.bin", "back-ok");
            AddEntry(archive, "deep/../../../escape_attempt.exe", "blocked");
        }

        ms.Position = 0;
        var extractResult = SafeZipExtractor.ExtractToDirectory(ms, zipTarget);
        Assert(extractResult.ExtractedFiles == 3, $"Esperado 3 arquivos extraídos, obtido {extractResult.ExtractedFiles}.");
        Assert(extractResult.SkippedUnsafeEntries == 1, $"Esperado 1 entrada insegura bloqueada, obtido {extractResult.SkippedUnsafeEntries}.");
        Assert(File.Exists(Path.Combine(zipTarget, "WebView2Loader.dll")), "WebView2Loader.dll com prefixo ../ deve ser normalizado e extraído.");
        Assert(File.Exists(Path.Combine(zipTarget, "sub", "slash_file.dll")), "Arquivo com barra inicial deve ser extraído.");
        Assert(File.Exists(Path.Combine(zipTarget, "back", "sub2", "shader.bin")), "Arquivo com barra invertida deve ser extraído.");
        Assert(!File.Exists(Path.Combine(tempBase, "escape_attempt.exe")), "Tentativa de escape ZipSlip não pode gravar fora do destino.");
    }

    // 10. Teste de payload Discord RPC completo com jogo atual e botões
    var mockSession = new ServerSessionInfo(
        "123456789",
        "11111111-2222-3333-4444-555555555555",
        "127.0.0.1",
        "mock.log",
        DateTimeOffset.UtcNow,
        "987654321",
        "Azure Latch",
        "https://tr.rbxcdn.com/icon.png",
        "Azure");

    var leagueGameJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.Leagues, mockSession, 4321);
    Assert(leagueGameJson.Contains("Azure Latch"), "Discord RPC deve exibir o nome do jogo atual.");
    Assert(leagueGameJson.Contains("Jogando via PilotStrap (LEAGUE)"), "Discord RPC Leagues deve exibir a edição no State.");
    Assert(leagueGameJson.Contains("https://tr.rbxcdn.com/icon.png"), "Discord RPC deve exibir o ícone do jogo.");
    Assert(leagueGameJson.Contains("Entrar no Servidor"), "Discord RPC deve incluir botão Entrar no Servidor.");
    // O Discord só aceita http(s) em botões: o "Entrar no Servidor" usa a página oficial de start.
    using (var rpcDoc = JsonDocument.Parse(leagueGameJson))
    {
        var activity = rpcDoc.RootElement.GetProperty("args").GetProperty("activity");
        var buttonsJson = activity.GetProperty("buttons").EnumerateArray().ToList();
        Assert(buttonsJson.Count == 2, "Discord RPC deve ter 2 botões (Entrar no Servidor + Página do Jogo).");
        foreach (var b in buttonsJson)
        {
            var url = b.GetProperty("url").GetString() ?? string.Empty;
            Assert(url.StartsWith("https://", StringComparison.Ordinal), $"Botão do Discord precisa de URL https (obtido: {url}).");
            Assert((b.GetProperty("label").GetString() ?? string.Empty).Length <= 32, "Label de botão do Discord deve ter no máximo 32 caracteres.");
        }

        Assert(buttonsJson[0].GetProperty("url").GetString() ==
               "https://www.roblox.com/games/start?placeId=123456789&gameInstanceId=11111111-2222-3333-4444-555555555555",
            "Botão Entrar no Servidor deve apontar para o servidor exato (placeId + gameInstanceId).");
        Assert(buttonsJson[1].GetProperty("url").GetString() == "https://www.roblox.com/games/123456789",
            "Discord RPC deve incluir botão Página do Jogo.");

        var assets = activity.GetProperty("assets");
        Assert(assets.GetProperty("small_text").GetString()!.Contains("LEAGUE"), "Tag da edição Leagues deve aparecer no ícone pequeno.");
        Assert(activity.GetProperty("timestamps").GetProperty("start").GetInt64() == mockSession.DetectedAtUtc.ToUnixTimeSeconds(),
            "O cronômetro do Discord deve usar o horário de entrada na partida.");
    }

    var freeGameJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession, 4321);
    Assert(freeGameJson.Contains("Jogando via PilotStrap (FREESTYLE)"), "Discord RPC FreeStyle deve exibir a edição no State.");
    Assert(freeGameJson.Contains("NOT FOR ANY SERIUS GAME TYPE"), "Tag da edição FreeStyle deve aparecer na presença.");

    // Sessão sem JobId válido: só o botão Página do Jogo
    var noJobJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession with { JobId = "N/A" }, 1);
    Assert(!noJobJson.Contains("gameInstanceId"), "Sem JobId não deve existir botão Entrar no Servidor.");

    // Opções do FreeStyle: sem botão Entrar; sem mostrar o jogo (padrão continua igual para a Leagues)
    var noJoinJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession, 1, showJoinButton: false);
    Assert(!noJoinJson.Contains("gameInstanceId") && noJoinJson.Contains("roblox.com/games/123456789\"") && noJoinJson.Contains("Azure Latch"), "Sem botão Entrar: o resto continua.");
    var hiddenJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession, 1, showGame: false);
    Assert(hiddenJson.Contains(DiscordRichPresencePipe.HiddenGameDetails) && !hiddenJson.Contains("Azure") && !hiddenJson.Contains("rbxcdn")
           && !hiddenJson.Contains("123456789") && !hiddenJson.Contains("gameInstanceId"), "Jogo escondido: sem nome, criador, ícone, place nem botões.");
    var defaultCfg = new LauncherConfig();
    Assert(defaultCfg.DiscordShowGame && defaultCfg.DiscordShowJoinButton, "Padrão: mostra jogo e botão (Leagues não muda).");

    // 11. Parser de log do RobloxActivityWatcher (entrada, IP UDMUX, horário real e saída)
    const string joinLog =
        "2026-12-01T10:00:00.000Z,1.0,1a2b,6 [FLog::Output] Settings loaded\n" +
        "2026-12-01T10:00:05.250Z,6.2,1a2b,6 [FLog::Output] ! Joining game '11111111-2222-3333-4444-555555555555' place 123456789 at 10.0.0.5\n" +
        "2026-12-01T10:00:06.000Z,7.0,1a2b,6 [FLog::Network] UDMUX Address = 128.116.50.7, Port = 55555 | RCC Server Address = 10.0.0.5, Port = 1\n";
    var parsed = RobloxActivityWatcher.ParseLog(joinLog, "mock.log", DateTimeOffset.UnixEpoch);
    Assert(parsed is not null, "Log com entrada em jogo deve gerar sessão.");
    Assert(parsed!.PlaceId == "123456789", "PlaceId deve vir da linha de entrada.");
    Assert(parsed.JobId == "11111111-2222-3333-4444-555555555555", "JobId deve vir da linha de entrada.");
    Assert(parsed.ServerIp == "128.116.50.7", "IP deve preferir o endereço UDMUX.");
    Assert(parsed.DetectedAtUtc == new DateTimeOffset(2026, 12, 1, 10, 0, 5, 250, TimeSpan.Zero),
        $"Horário da sessão deve ser o da linha de entrada (obtido {parsed.DetectedAtUtc:O}).");

    var leftLog = joinLog + "2026-12-01T10:30:00.000Z,9.0,1a2b,6 [FLog::Network] Time to disconnect replication data: 0.01\n";
    Assert(RobloxActivityWatcher.ParseLog(leftLog, "mock.log", DateTimeOffset.UnixEpoch) is null,
        "Depois de sair da partida não deve existir sessão ativa.");

    var rejoinLog = leftLog +
        "2026-12-01T10:31:00.000Z,9.5,1a2b,6 [FLog::Output] ! Joining game '99999999-8888-7777-6666-555555555555' place 42 at 10.0.0.9\n";
    var rejoined = RobloxActivityWatcher.ParseLog(rejoinLog, "mock.log", DateTimeOffset.UnixEpoch);
    Assert(rejoined is not null && rejoined.PlaceId == "42" && rejoined.ServerIp == "10.0.0.9",
        "Nova entrada depois de sair deve virar a sessão atual.");
    Assert(RobloxActivityWatcher.ParseLog("sem nada relevante", "mock.log", DateTimeOffset.UnixEpoch) is null,
        "Log sem entrada em jogo não deve gerar sessão.");

    // 11b. Leitura incremental do log: mesmo resultado do ParseLog, lendo só o que foi acrescentado
    var tailPath = Path.Combine(tempBase, "tail.log");
    var tail = new RobloxActivityWatcher.LogTail();
    var half = joinLog.Length / 2; // corta no meio da linha de entrada
    File.WriteAllText(tailPath, joinLog[..half]);
    Assert(tail.Read(tailPath, DateTimeOffset.UnixEpoch) is null, "Linha de entrada incompleta ainda não vira sessão.");
    File.AppendAllText(tailPath, joinLog[half..]);
    Assert(tail.Read(tailPath, DateTimeOffset.UnixEpoch) == parsed with { LogFilePath = tailPath }, "Incremental = ParseLog no arquivo inteiro.");
    File.AppendAllText(tailPath, leftLog[joinLog.Length..]);
    Assert(tail.Read(tailPath, DateTimeOffset.UnixEpoch) is null, "Incremental: saída da partida limpa a sessão.");
    File.AppendAllText(tailPath, rejoinLog[leftLog.Length..]);
    Assert(tail.Read(tailPath, DateTimeOffset.UnixEpoch) == rejoined! with { LogFilePath = tailPath }, "Incremental: nova entrada vira a sessão atual.");
    File.WriteAllText(tailPath, "x\n");
    Assert(tail.Read(tailPath, DateTimeOffset.UnixEpoch) is null, "Arquivo truncado recomeça do zero.");

    // 11c. Limpeza de logs antigos do Roblox (só .log com mais de N dias; o resto fica)
    var cleanDir = Path.Combine(tempBase, "roblox_logs");
    Directory.CreateDirectory(cleanDir);
    var cleanNow = DateTime.UtcNow;
    foreach (var (name, ageDays) in new[] { ("velho.log", 10), ("novo.log", 1), ("velho.txt", 10) })
    {
        var p = Path.Combine(cleanDir, name);
        File.WriteAllText(p, "x");
        File.SetLastWriteTimeUtc(p, cleanNow.AddDays(-ageDays));
    }
    Assert(RobloxLogCleaner.DeleteOlderThan(cleanDir, TimeSpan.FromDays(7), cleanNow) == 1
           && !File.Exists(Path.Combine(cleanDir, "velho.log")) && File.Exists(Path.Combine(cleanDir, "novo.log"))
           && File.Exists(Path.Combine(cleanDir, "velho.txt")), "Limpeza apaga só .log mais velhos que o limite.");
    Assert(RobloxLogCleaner.DeleteOlderThan(cleanDir, TimeSpan.Zero, cleanNow) == 0, "Limite 0 = desligado.");

    // 11e. Limpeza do %TEMP%\Roblox: apaga arquivos e subpastas, mantém a pasta
    var tempRoblox = Path.Combine(tempBase, "temp_roblox");
    Directory.CreateDirectory(Path.Combine(tempRoblox, "sounds"));
    File.WriteAllText(Path.Combine(tempRoblox, "a.bin"), "x");
    File.WriteAllText(Path.Combine(tempRoblox, "sounds", "b.ogg"), "x");
    Assert(RobloxLogCleaner.ClearDirectory(tempRoblox) == 2 && Directory.Exists(tempRoblox)
           && !Directory.EnumerateFileSystemEntries(tempRoblox).Any(), "Limpeza do temp apaga tudo dentro.");

    // 11f. Local do servidor a partir da resposta do ipinfo
    Assert(RobloxActivityWatcher.FormatServerLocation("{\"city\":\"Miami\",\"region\":\"Florida\",\"country\":\"US\"}") == "Miami, Florida, US"
           && RobloxActivityWatcher.FormatServerLocation("{\"city\":\"Singapore\",\"region\":\"Singapore\",\"country\":\"SG\"}") == "Singapore, SG"
           && RobloxActivityWatcher.FormatServerLocation("{\"ip\":\"10.0.0.1\",\"bogon\":true}") is null, "Local do servidor.");

    // 11g. Mods: fonte e cursor trocam com backup e voltam ao original
    var modVersion = Path.Combine(tempBase, "mod_version");
    var families = Path.Combine(modVersion, "content", "fonts", "families");
    var cursors = Path.Combine(modVersion, "content", "textures", "Cursors", "KeyboardMouse");
    Directory.CreateDirectory(families);
    Directory.CreateDirectory(cursors);
    const string familyJson = "{\"faces\":[{\"assetId\":\"rbxasset://fonts/BuilderSans-Regular.otf\"}]}";
    File.WriteAllText(Path.Combine(families, "BuilderSans.json"), familyJson);
    File.WriteAllText(Path.Combine(families, "TwemojiMozilla.json"), "{\"faces\":[{\"assetId\":\"rbxasset://fonts/TwemojiMozilla.ttf\"}]}");
    File.WriteAllText(Path.Combine(cursors, "ArrowCursor.png"), "orig");
    var myFont = Path.Combine(tempBase, "minha.ttf");
    var myCursor = Path.Combine(tempBase, "meu.png");
    File.WriteAllText(myFont, "font");
    File.WriteAllText(myCursor, "cursor");
    AssetModificationManager.ApplyFont(modVersion, myFont);
    AssetModificationManager.ApplyCursor(modVersion, myCursor);
    Assert(File.ReadAllText(Path.Combine(families, "BuilderSans.json")).Contains("rbxasset://fonts/PilotStrapFont.ttf")
           && File.ReadAllText(Path.Combine(families, "TwemojiMozilla.json")).Contains("TwemojiMozilla.ttf")
           && File.Exists(Path.Combine(modVersion, "content", "fonts", "PilotStrapFont.ttf"))
           && File.ReadAllText(Path.Combine(cursors, "ArrowCursor.png")) == "cursor", "Mods aplicados (emoji intacto).");
    AssetModificationManager.ApplyFont(modVersion, myFont); // segunda vez não pode perder o original
    AssetModificationManager.ApplyFont(modVersion, null);
    AssetModificationManager.ApplyCursor(modVersion, null);
    Assert(File.ReadAllText(Path.Combine(families, "BuilderSans.json")) == familyJson
           && !File.Exists(Path.Combine(modVersion, "content", "fonts", "PilotStrapFont.ttf"))
           && File.ReadAllText(Path.Combine(cursors, "ArrowCursor.png")) == "orig", "Mods desfeitos voltam ao original.");

    // 11h. Tempo de jogo por jogo
    var playStore = new GameHistoryStore(Path.Combine(tempBase, "play_history.json"));
    playStore.Upsert(new RecentGame { PlaceId = "1818", Name = "Teste", LastJoinedUtc = DateTimeOffset.UtcNow });
    Assert(playStore.AddPlayTime("1818", TimeSpan.FromMinutes(70)) && !playStore.AddPlayTime("999", TimeSpan.FromMinutes(1))
           && playStore.Items[0].PlaySeconds == 4200, "Tempo de jogo somado só em jogo do histórico.");
    Assert(PilotStrap.Core.UI.RecentGameCard.FormatPlayTime(4200) == "1 h 10 min" && PilotStrap.Core.UI.RecentGameCard.FormatPlayTime(300) == "5 min",
        "Formato do tempo de jogo.");

    // 11i. Arrastar e soltar mods: só fonte e png viram mod
    Assert(PilotStrap.FreeStyle.MainWindow.ModKindFor(@"C:\x\Minha.TTF") == "font" && PilotStrap.FreeStyle.MainWindow.ModKindFor("a.otf") == "font"
           && PilotStrap.FreeStyle.MainWindow.ModKindFor("seta.png") == "cursor" && PilotStrap.FreeStyle.MainWindow.ModKindFor("virus.exe") is null,
        "Tipo de mod pelo arquivo arrastado.");

    // 11d. Checklist pré-voo: versão curta e contagem de flags
    Assert(PilotStrap.Core.UI.LauncherChecklist.ShortClientVersion("version-1a2b3c4d5e6f7a8b") == "1a2b3c4d"
           && PilotStrap.Core.UI.LauncherChecklist.ShortClientVersion(null) == "baixa ao jogar", "Versão curta do cliente.");
    var checklistJson = Path.Combine(tempBase, "checklist_flags.json");
    File.WriteAllText(checklistJson, "{\"FFlagA\":\"True\",\"DFIntB\":\"2\"}");
    Assert(PilotStrap.Core.UI.LauncherChecklist.CountFlags(checklistJson) == 2
           && PilotStrap.Core.UI.LauncherChecklist.CountFlags(Path.Combine(tempBase, "nao_existe.json")) == 0, "Contagem de flags.");

    // 12. SafeZipExtractor: nomes com ':' (drive / Alternate Data Stream) são bloqueados
    var adsTarget = Path.Combine(tempBase, "zip_ads_test");
    using (var ms = new MemoryStream())
    {
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(archive.CreateEntry("ok/file.txt").Open())) { w.Write("ok"); }
            using (var w = new StreamWriter(archive.CreateEntry("evil.txt:hidden").Open())) { w.Write("ads"); }
            using (var w = new StreamWriter(archive.CreateEntry("C:/Windows/evil.dll").Open())) { w.Write("drive"); }
        }

        ms.Position = 0;
        var adsResult = SafeZipExtractor.ExtractToDirectory(ms, adsTarget);
        Assert(adsResult.ExtractedFiles == 1 && adsResult.SkippedUnsafeEntries == 2,
            $"Entradas com ':' devem ser bloqueadas (extraídos {adsResult.ExtractedFiles}, bloqueados {adsResult.SkippedUnsafeEntries}).");
        Assert(!Directory.EnumerateFiles(adsTarget, "*.part", SearchOption.AllDirectories).Any(), "Nenhum .part pode sobrar após a extração.");
    }

    // 13. Leagues: trava anti-ReShade / DLL proxy (remove, registra e reprova a auditoria)
    var leaguesVersionDir = leaguesEnv.GetVersionDirectory("version-pcchecktest");
    Directory.CreateDirectory(Path.Combine(leaguesVersionDir, "reshade-shaders", "Shaders"));
    File.WriteAllText(Path.Combine(leaguesVersionDir, "RobloxPlayerBeta.exe"), "fake-client");
    File.WriteAllText(Path.Combine(leaguesVersionDir, "dxgi.dll"), "MZ-proxy");
    File.WriteAllText(Path.Combine(leaguesVersionDir, "d3d11.dll"), "MZ-proxy");
    File.WriteAllText(Path.Combine(leaguesVersionDir, "ReShade.ini"), "[GENERAL]");
    var guardReport = leaguesPolicy.SanitizeAndPersist(leaguesEnv, leagueConfig);
    Assert(guardReport.RemovedForeignModules.Count == 4, $"Leagues deve remover 4 itens proibidos (removidos: {guardReport.RemovedForeignModules.Count}).");
    Assert(!guardReport.PassedAudit, "Encontrar ReShade/DLL proxy deve reprovar o PassedAudit.");
    Assert(!File.Exists(Path.Combine(leaguesVersionDir, "dxgi.dll")) && !File.Exists(Path.Combine(leaguesVersionDir, "ReShade.ini"))
           && !Directory.Exists(Path.Combine(leaguesVersionDir, "reshade-shaders")), "Arquivos de ReShade devem sumir da versão Leagues.");
    Assert(File.Exists(Path.Combine(leaguesVersionDir, "RobloxPlayerBeta.exe")), "O guard não pode apagar arquivos do cliente.");
    Assert(File.ReadAllText(leaguesEnv.AuditReportPath).Contains("RemovedForeignModules"), "AuditReport.json deve registrar os módulos removidos.");
    Assert(LeaguesHardcodedPolicy.ContainsBlacklistedSubstring("DFIntTaskSchedulerTargetFps") == false, "Sanidade da blacklist.");

    File.WriteAllText(Path.Combine(leaguesVersionDir, "dxgi.dll"), "MZ-proxy");
    using (File.Open(Path.Combine(leaguesVersionDir, "dxgi.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
    {
        bool blocked = false;
        try
        {
            LeaguesClientIntegrityGuard.EnsureLaunchAllowedAsync(leaguesEnv, leaguesVersionDir).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException)
        {
            blocked = true;
        }

        Assert(blocked, "Launch da Leagues deve ser bloqueado se uma DLL proxy não puder ser removida.");
    }

    LeaguesClientIntegrityGuard.EnsureLaunchAllowedAsync(leaguesEnv, leaguesVersionDir).GetAwaiter().GetResult();
    Assert(!File.Exists(Path.Combine(leaguesVersionDir, "dxgi.dll")), "Depois de liberado o arquivo, o guard deve removê-lo e permitir o launch.");

    // 14. Leagues não contém nenhum código de ReShade (nem tipos, nem referência ao namespace do FreeStyle)
    Assert(!typeof(LeaguesHardcodedPolicy).Assembly.GetTypes().Any(t => t.FullName!.Contains("ReShade", StringComparison.OrdinalIgnoreCase)),
        "O assembly PilotStrap-Leagues não pode conter tipos de ReShade.");
    Assert(!typeof(LeaguesHardcodedPolicy).Assembly.GetReferencedAssemblies().Any(a => a.Name == "PilotStrap-FreeStyle"),
        "PilotStrap-Leagues não pode referenciar o assembly do FreeStyle.");
    if (Directory.Exists(srcRoot))
    {
        foreach (var csFile in Directory.GetFiles(Path.Combine(srcRoot, "PilotStrap.Leagues"), "*.cs", SearchOption.AllDirectories)
                     .Concat(Directory.GetFiles(Path.Combine(srcRoot, "PilotStrap.Core"), "*.cs", SearchOption.AllDirectories)))
        {
            var content = File.ReadAllText(csFile);
            Assert(!content.Contains("ReShadeManager", StringComparison.Ordinal) && !content.Contains("PilotStrap.FreeStyle", StringComparison.Ordinal),
                $"Código de ReShade/FreeStyle encontrado fora do FreeStyle: {csFile}");
        }
    }

    // 15. ReShade (FreeStyle): extração da DLL do instalador, aplicar, preset e remover
    var fakeDll = new byte[] { (byte)'M', (byte)'Z', 0x90, 0x00, 1, 2, 3, 4 };
    byte[] fakeSetup;
    using (var zipMs = new MemoryStream())
    {
        using (var archive = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var es = archive.CreateEntry("ReShade64.dll").Open();
            es.Write(fakeDll);
        }

        // Simula o .exe do instalador: um stub PE com o .zip anexado no fim
        var stub = new byte[4096];
        stub[0] = (byte)'M';
        stub[1] = (byte)'Z';
        fakeSetup = stub.Concat(zipMs.ToArray()).ToArray();
    }

    var extractedDll = ReShadeManager.ExtractDllFromSetup(fakeSetup);
    Assert(extractedDll is not null && extractedDll.SequenceEqual(fakeDll), "ReShade64.dll deve ser extraído do instalador (zip anexado).");
    Assert(ReShadeManager.ExtractDllFromSetup(new byte[] { 1, 2, 3 }) is null, "Instalador inválido não deve gerar DLL.");

    using (var reshade = new ReShadeManager(freeEnv))
    {
        Assert(reshade.RootDirectory.StartsWith(freeEnv.RootDirectory, StringComparison.OrdinalIgnoreCase), "ReShade deve ficar na pasta isolada do FreeStyle.");
        Assert(reshade.ListPresetFiles().Contains(ReShadeManager.DefaultPresetFileName), "Presets prontos devem ser criados.");

        File.WriteAllBytes(reshade.DllCachePath, extractedDll!);
        reshade.Settings.DllSha256 = Convert.ToHexString(SHA256.HashData(extractedDll!));
        Directory.CreateDirectory(Path.Combine(reshade.ShadersDirectory, "SweetFX"));
        File.WriteAllText(Path.Combine(reshade.ShadersDirectory, "SweetFX", "CAS.fx"), "uniform float Sharpening;\ntechnique ContrastAdaptiveSharpen\n{\n}\n");
        File.WriteAllText(Path.Combine(reshade.ShadersDirectory, "SweetFX", "Vibrance.fx"), "technique Vibrance { }\n");
        Assert(reshade.IsOverlayReady, "Com DLL e efeitos (inclusive em subpastas), o overlay fica pronto.");

        var custom = reshade.CreateCustomPreset(new[] { "Vibrance.fx", "CAS.fx", "NaoExiste.fx" });
        var customText = File.ReadAllText(Path.Combine(reshade.PresetsDirectory, custom));
        Assert(customText.Contains("Techniques=Vibrance@Vibrance.fx,ContrastAdaptiveSharpen@CAS.fx"),
            "Preset personalizado deve usar o nome real da técnica (CAS.fx -> ContrastAdaptiveSharpen), só shaders instalados, na ordem.");
        Assert(reshade.Settings.PresetFileName == ReShadeManager.CustomPresetFileName, "Preset criado deve ficar selecionado.");

        // Overlay: nada vai para a pasta do Roblox; o dxgi.dll de versões antigas é limpo.
        var freeVersionDir = freeEnv.GetVersionDirectory("version-reshadetest");
        Directory.CreateDirectory(freeVersionDir);
        File.WriteAllBytes(Path.Combine(freeVersionDir, ReShadeManager.ProxyDllName), extractedDll!);
        File.WriteAllText(Path.Combine(freeVersionDir, ReShadeManager.IniFileName), "[GENERAL]");
        reshade.SetEnabled(true);
        reshade.PreLaunchAsync(freeVersionDir).GetAwaiter().GetResult();
        Assert(!File.Exists(Path.Combine(freeVersionDir, ReShadeManager.ProxyDllName)) && !File.Exists(Path.Combine(freeVersionDir, ReShadeManager.IniFileName)),
            "Com o overlay, o ReShade nunca fica na pasta do Roblox (dxgi.dll antigo removido).");
        var ini = File.ReadAllText(reshade.OverlayIniPath);
        Assert(ini.Contains("EffectSearchPaths=" + reshade.ShadersDirectory) && ini.Contains("PresetPath=" + Path.Combine(reshade.PresetsDirectory, custom)),
            "ReShade.ini do overlay deve apontar para os efeitos e o preset da pasta isolada.");
        Assert(ini.Contains("PerformanceMode=1") && ini.Contains("SkipLoadingDisabledEffects=1"), "ReShade do overlay em modo de desempenho.");
        Assert(reshade.OverlayIniPath.StartsWith(freeEnv.RootDirectory, StringComparison.OrdinalIgnoreCase), "ReShade.ini do overlay fica na pasta do FreeStyle.");

        var importSrc = Path.Combine(tempBase, "meu preset.ini");
        File.WriteAllText(importSrc, "Techniques=Vibrance@Vibrance.fx\n");
        Assert(reshade.ImportPreset(importSrc) == "meu preset.ini", "Importar preset deve copiar e selecionar.");
        var badSrc = Path.Combine(tempBase, "nao-e-preset.ini");
        File.WriteAllText(badSrc, "qualquer coisa");
        bool rejected = false;
        try { reshade.ImportPreset(badSrc); } catch (InvalidOperationException) { rejected = true; }
        Assert(rejected, "Arquivo sem Techniques= não pode ser importado como preset.");

        bool outsideBlocked = false;
        File.WriteAllText(Path.Combine(leaguesVersionDir, "dxgi.dll"), "nao-e-nosso");
        try { reshade.RemoveFromVersion(leaguesVersionDir); } catch (InvalidOperationException) { outsideBlocked = true; }
        Assert(outsideBlocked && File.Exists(Path.Combine(leaguesVersionDir, "dxgi.dll")),
            "O ReShade do FreeStyle nunca mexe fora das versões do FreeStyle (ex.: pasta da Leagues).");
        File.Delete(Path.Combine(leaguesVersionDir, "dxgi.dll"));

        reshade.Uninstall();
        Assert(!reshade.IsDllReady && !reshade.Settings.Enabled && !reshade.AreShadersReady, "Desinstalar apaga DLL e efeitos e desativa.");
        Assert(reshade.ListPresetFiles().Contains("meu preset.ini"), "Desinstalar mantém os presets do usuário.");
    }

    // 16b. Presets prontos só usam efeitos dos pacotes oficiais baixados (padrão, SweetFX e prod80)
    using (var reshade = new ReShadeManager(freeEnv))
    {
        Assert(ReShadeManager.ShaderPackages.Count == 3 && ReShadeManager.ShaderPackages.All(p => p.Url.StartsWith("https://github.com/", StringComparison.Ordinal)),
            "Três pacotes oficiais de efeitos, baixados do GitHub.");
        var knownEffects = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CAS.fx", "Vibrance.fx", "Curves.fx", "Tonemap.fx", "Vignette.fx",
            "PD80_01A_RT_Correct_Contrast.fx", "PD80_02_Bloom.fx", "PD80_04_Color_Temperature.fx"
        };
        foreach (var preset in reshade.ListPresetFiles().Where(n => n.StartsWith("PilotStrap - ", StringComparison.Ordinal) && n != ReShadeManager.CustomPresetFileName))
        {
            var text = File.ReadAllText(Path.Combine(reshade.PresetsDirectory, preset));
            var techniquesLine = text.Split('\n').First(l => l.StartsWith("Techniques=", StringComparison.Ordinal));
            foreach (var entry in techniquesLine["Techniques=".Length..].Trim().Split(','))
            {
                Assert(knownEffects.Contains(entry.Split('@')[1]), $"Preset {preset} usa {entry}, fora dos pacotes baixados.");
            }
        }

        Assert(File.ReadAllText(Path.Combine(reshade.PresetsDirectory, ReShadeManager.DefaultPresetFileName)).Contains("ContrastAdaptiveSharpen@CAS.fx"),
            "Preset padrão é o leve (CAS + Vibrance).");
    }

    // 16c. Overlay: escolha da janela do Roblox, recorte da área de jogo e bloqueio da Leagues (sem tela)
    var robloxWindow = PilotStrap.FreeStyle.Overlay.OverlayTargeting.PickRobloxWindow(new[]
    {
        new PilotStrap.FreeStyle.Overlay.WindowCandidate(11, "RobloxPlayerBeta", true, true, "tool", new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 3000, 3000)),
        new PilotStrap.FreeStyle.Overlay.WindowCandidate(22, "RobloxPlayerBeta", true, false, "Roblox", new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 1920, 1080)),
        new PilotStrap.FreeStyle.Overlay.WindowCandidate(33, "RobloxPlayerBeta", false, false, "oculta", new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 2560, 1440)),
        new PilotStrap.FreeStyle.Overlay.WindowCandidate(44, "notepad", true, false, "Bloco", new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 2560, 1440))
    });
    Assert(robloxWindow == 22, "Overlay escolhe a janela principal visível do Roblox Player.");

    var crop = PilotStrap.FreeStyle.Overlay.OverlayTargeting.ComputeCrop(
        new PilotStrap.FreeStyle.Overlay.ScreenRect(100, 50, 1380, 800), new PilotStrap.FreeStyle.Overlay.ScreenRect(108, 81, 1372, 792), 1280, 750);
    Assert(crop == new PilotStrap.FreeStyle.Overlay.ScreenRect(8, 31, 1272, 742), $"Recorte tira a barra de título e as bordas (obtido {crop}).");
    var fullscreen = PilotStrap.FreeStyle.Overlay.OverlayTargeting.ComputeCrop(
        new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 1920, 1080), new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 1920, 1080), 1920, 1080);
    Assert(fullscreen == new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 1920, 1080), "Tela cheia: recorte é o frame inteiro.");
    var clamped = PilotStrap.FreeStyle.Overlay.OverlayTargeting.ComputeCrop(
        new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 800, 600), new PilotStrap.FreeStyle.Overlay.ScreenRect(0, 0, 1920, 1080), 800, 600);
    Assert(clamped.Right <= 800 && clamped.Bottom <= 600, "Recorte nunca passa do tamanho do frame.");

    Assert(PilotStrap.FreeStyle.Overlay.OverlayTargeting.IsLeaguesClientPath(@"C:\Users\x\AppData\Local\PilotStrapLeagues\Versions\v\RobloxPlayerBeta.exe")
           && !PilotStrap.FreeStyle.Overlay.OverlayTargeting.IsLeaguesClientPath(@"C:\Users\x\AppData\Local\PilotStrapFreeStyle\Versions\v\RobloxPlayerBeta.exe"),
        "O overlay se recusa a rodar sobre o Roblox aberto pela Leagues.");
    Assert(PilotStrap.FreeStyle.Overlay.OverlayTargeting.ShouldShow(true, false, true, false)
           && !PilotStrap.FreeStyle.Overlay.OverlayTargeting.ShouldShow(true, false, false, false)
           && !PilotStrap.FreeStyle.Overlay.OverlayTargeting.ShouldShow(true, true, true, false)
           && PilotStrap.FreeStyle.Overlay.OverlayTargeting.ShouldShow(true, false, false, true),
        "Overlay só aparece com o Roblox em primeiro plano (ou com o menu aberto) e nunca minimizado.");

    // 16. Shaders: pacote no formato do GitHub (reshade-shaders-slim/Shaders, /Textures)
    using (var reshade = new ReShadeManager(freeEnv))
    using (var shaderZip = new MemoryStream())
    {
        using (var archive = new ZipArchive(shaderZip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(archive.CreateEntry("reshade-shaders-slim/Shaders/FXAA.fx").Open())) { w.Write("// fx"); }
            using (var w = new StreamWriter(archive.CreateEntry("reshade-shaders-slim/Shaders/ReShade.fxh").Open())) { w.Write("// h"); }
            using (var w = new StreamWriter(archive.CreateEntry("reshade-shaders-slim/Textures/noise.png").Open())) { w.Write("png"); }
            using (var w = new StreamWriter(archive.CreateEntry("../../escape.fx").Open())) { w.Write("x"); }
        }

        reshade.InstallShaderPackage(shaderZip.ToArray());
        Assert(reshade.ListShaderFiles().SequenceEqual(new[] { "FXAA.fx" }), "Shaders devem ser instalados a partir da pasta Shaders do pacote.");
        Assert(File.Exists(Path.Combine(reshade.TexturesDirectory, "noise.png")), "Texturas devem ser instaladas.");

        // Vários pacotes oficiais de uma vez (SweetFX traz os efeitos numa subpasta) são mesclados.
        static byte[] Package(params (string Path, string Content)[] files)
        {
            using var ms = new MemoryStream();
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (path, content) in files)
                {
                    using var w = new StreamWriter(archive.CreateEntry(path).Open());
                    w.Write(content);
                }
            }

            return ms.ToArray();
        }

        reshade.InstallShaderPackages(new[]
        {
            Package(("reshade-shaders-slim/Shaders/ReShade.fxh", "//"), ("reshade-shaders-slim/Shaders/Deband.fx", "technique Deband {}")),
            Package(("SweetFX-master/Shaders/SweetFX/CAS.fx", "technique ContrastAdaptiveSharpen {}"), ("SweetFX-master/Textures/lut.png", "png")),
            Package(("prod80-ReShade-Repository-master/Shaders/PD80_02_Bloom.fx", "technique prod80_02_Bloom {}"))
        });
        Assert(reshade.ListShaderFiles().SequenceEqual(new[] { "CAS.fx", "Deband.fx", "PD80_02_Bloom.fx" }, StringComparer.OrdinalIgnoreCase),
            $"Os três pacotes devem ser mesclados (obtido: {string.Join(", ", reshade.ListShaderFiles())}).");
        Assert(File.Exists(Path.Combine(reshade.ShadersDirectory, "SweetFX", "CAS.fx")) && File.Exists(Path.Combine(reshade.TexturesDirectory, "lut.png")),
            "Subpastas e texturas dos pacotes são preservadas.");
        Assert(reshade.TechniqueNameOf("PD80_02_Bloom.fx") == "prod80_02_Bloom", "Nome da técnica lido do .fx.");
    }

    // 18. Discord RPC: jogo em destaque + strap em uso (state, ícone grande e ícone pequeno)
    using (var doc = JsonDocument.Parse(DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession, 1)))
    {
        var activity = doc.RootElement.GetProperty("args").GetProperty("activity");
        Assert(activity.GetProperty("details").GetString() == "Azure Latch", "O nome do jogo deve ser o details da presença.");
        Assert(activity.GetProperty("state").GetString() == "Jogando via PilotStrap (FREESTYLE)", "O strap em uso deve aparecer no state.");
        Assert(activity.GetProperty("status_display_type").GetInt32() == 2, "A lista de membros deve mostrar o nome do jogo (status_display_type = 2).");
        Assert(activity.GetProperty("type").GetInt32() == 0, "Atividade deve ser do tipo Jogando.");
        var largeText = activity.GetProperty("assets").GetProperty("large_text").GetString()!;
        Assert(largeText.Contains("Azure Latch") && largeText.Contains("por Azure") && largeText.Contains("PilotStrap FREESTYLE"),
            $"Ícone grande deve mostrar jogo, criador e strap (obtido '{largeText}').");
    }

    Assert(DiscordRichPresencePipe.DefaultClientId == "1577304071440961769", "O Rich Presence deve usar o app oficial Pilot strap por padrão.");
    Assert(DiscordRichPresencePipe.BuildGameLargeText("Jogo", null, EditionKind.Leagues) == "Jogo • via PilotStrap LEAGUE",
        "Sem criador, o texto do ícone grande mostra jogo e strap.");

    // 19. Argumentos de protocolo (site e deep link) para a janela inicial
    Assert(LaunchArguments.FindRobloxUri(new[] { "--x", "roblox-player:1+launchmode:play" }) == "roblox-player:1+launchmode:play", "Link roblox-player: deve ser reconhecido.");
    Assert(LaunchArguments.FindRobloxUri(new[] { "roblox://experiences/start?placeId=1" }) == "roblox://experiences/start?placeId=1", "Deep link roblox:// deve ser reconhecido.");
    Assert(LaunchArguments.FindRobloxUri(new[] { "--settings" }) is null && LaunchArguments.HasFlag(new[] { "--SETTINGS" }, "--settings"),
        "Flags não são confundidas com links e comparam sem diferenciar maiúsculas.");
    Assert(PilotStrap.Core.UI.RecentGameCard.BuildLaunchUri("42") == "roblox://experiences/start?placeId=42", "Botão Jogar deve abrir o place pelo deep link.");

    // 20. Histórico "Continuar jogando": um por place, mais recente primeiro, limite, merge e persistência
    var historyPath = Path.Combine(tempBase, "history", "recent-games.json");
    var history = new GameHistoryStore(historyPath);
    var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    for (int i = 0; i < GameHistoryStore.MaxEntries + 3; i++)
    {
        history.Upsert(new RecentGame { PlaceId = (1000 + i).ToString(), Name = $"Place {1000 + i}", LastJoinedUtc = t0.AddMinutes(i) });
    }

    Assert(history.Items.Count == GameHistoryStore.MaxEntries, "Histórico deve guardar no máximo 12 jogos.");
    Assert(history.Items[0].PlaceId == (1000 + GameHistoryStore.MaxEntries + 2).ToString(), "Mais recente deve vir primeiro.");
    Assert(!history.Upsert(new RecentGame { PlaceId = "abc", Name = "x" }), "PlaceId inválido é ignorado.");

    var newestId = history.Items[0].PlaceId;
    Assert(history.Upsert(new RecentGame { PlaceId = newestId, UniverseId = "77", Name = "Jogo Real", Creator = "Criador", ThumbnailUrl = "https://tr.rbxcdn.com/t.png", LastJoinedUtc = t0 }),
        "Metadados novos devem atualizar o jogo existente.");
    var merged = history.Items.First(g => g.PlaceId == newestId);
    Assert(merged.Name == "Jogo Real" && merged.Creator == "Criador" && merged.LastJoinedUtc > t0, "Merge mantém o horário mais recente e completa os dados.");
    Assert(!history.Upsert(new RecentGame { PlaceId = newestId, Name = $"Place {newestId}", LastJoinedUtc = t0 }), "Nome genérico não sobrescreve o nome real.");

    history.Save();
    var reloaded = new GameHistoryStore(historyPath);
    Assert(reloaded.Items.Count == GameHistoryStore.MaxEntries && reloaded.Items[0].Name == "Jogo Real", "Histórico deve persistir em disco.");

    // 20b. Jogo com tempo jogado não some do disco quando sai da lista; favorito não sai da lista
    var timePath = Path.Combine(tempBase, "history", "play-time.json");
    var timed = new GameHistoryStore(timePath);
    timed.Upsert(new RecentGame { PlaceId = "1", Name = "Antigo", LastJoinedUtc = t0 });
    timed.Upsert(new RecentGame { PlaceId = "2", Name = "Favorito", LastJoinedUtc = t0 });
    timed.Upsert(new RecentGame { PlaceId = "3", Name = "Sem tempo", LastJoinedUtc = t0 });
    Assert(timed.AddPlayTime("1", TimeSpan.FromMinutes(90)), "Tempo entra no jogo da lista.");
    timed.SetFavorite("2", true);
    for (int i = 0; i < GameHistoryStore.MaxEntries; i++)
    {
        timed.Upsert(new RecentGame { PlaceId = (500 + i).ToString(), Name = $"Novo {i}", LastJoinedUtc = t0.AddHours(i + 1) });
    }

    timed.Save();
    timed = new GameHistoryStore(timePath);
    Assert(timed.Items.Count == GameHistoryStore.MaxEntries + 1 && timed.Items.Any(g => g.PlaceId == "2" && g.IsFavorite), "Favorito fica além dos 12 recentes.");
    Assert(timed.Items.All(g => g.PlaceId is not ("1" or "3")), "Jogos antigos saem da lista.");
    Assert(timed.Played is [{ PlaceId: "1", PlaySeconds: 5400 }], "O tempo do jogo que saiu da lista continua salvo.");
    Assert(!File.ReadAllText(timePath).Contains("Sem tempo"), "Jogo antigo sem tempo é apagado.");
    var playDay = new DateOnly(2026, 12, 17);
    Assert(GameHistoryStore.DescribePlayTime(timed.Played, playDay.AddYears(-1)) == "Tempo jogado: 1 h 30 min · Mais jogados: Antigo (1 h 30 min)", GameHistoryStore.DescribePlayTime(timed.Played, playDay.AddYears(-1)));
    Assert(GameHistoryStore.DescribePlayTime([]) == "", "Sem tempo, sem texto.");
    timed.Upsert(new RecentGame { PlaceId = "1", Name = "Antigo", LastJoinedUtc = t0.AddDays(2) });
    Assert(timed.Items[0] is { PlaceId: "1", PlaySeconds: 5400 }, "Ao voltar ao jogo, o tempo antigo continua somando.");

    var weekPath = Path.Combine(tempBase, "history", "week.json");
    var weekly = new GameHistoryStore(weekPath) { TracksWeek = true };
    weekly.Upsert(new RecentGame { PlaceId = "1", Name = "Semana", LastJoinedUtc = t0 });
    weekly.AddPlayTime("1", TimeSpan.FromHours(5), playDay.AddDays(-7));
    weekly.AddPlayTime("1", TimeSpan.FromHours(2), playDay.AddDays(-6));
    weekly.AddPlayTime("1", TimeSpan.FromHours(1), playDay);
    weekly.Save();
    weekly = new GameHistoryStore(weekPath);
    Assert(GameHistoryStore.DescribePlayTime(weekly.Played, playDay).StartsWith("Tempo jogado: 8 h 00 min (3 h 00 min nos últimos 7 dias)"), GameHistoryStore.DescribePlayTime(weekly.Played, playDay));
    Assert(weekly.Played[0].DaySeconds.Count == 2, "Dia fora da semana não fica guardado.");
    using (new FileStream(weekPath, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        bool clearFailed = false;
        try { weekly.ClearPlayTime(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { clearFailed = true; }
        Assert(clearFailed && weekly.Played is [{ PlaySeconds: 8 * 3600, DaySeconds.Count: 2 }], "Arquivo preso: o tempo não some da tela.");
    }

    // Duas janelas abertas: apagar em uma não volta quando a outra grava
    var otherWindow = new GameHistoryStore(weekPath);
    weekly.ClearPlayTime();
    otherWindow.AddPlayTime("1", TimeSpan.FromSeconds(10));
    otherWindow.Save();
    Assert(new GameHistoryStore(weekPath).Played is [{ PlaySeconds: 10, DaySeconds.Count: 0 }], "A outra janela parte do que está no disco (e sem TracksWeek não guarda dias).");
    Assert(Directory.GetFiles(Path.GetDirectoryName(weekPath)!, "*.part").Length == 0, "Sem sobra de gravação.");
    weekly.ClearPlayTime();
    Assert(weekly.Played.Count == 0 && new GameHistoryStore(weekPath).Items is [{ PlaceId: "1", PlaySeconds: 0 }], "Apagar o tempo mantém o jogo na lista.");
    File.WriteAllText(weekPath, "[{\"PlaceId\":\"1\",\"Name\":\"a\",\"DaySeconds\":null}]");
    Assert(GameHistoryStore.DescribePlayTime(new GameHistoryStore(weekPath).Played) == "", "DaySeconds nulo não quebra.");

    // 20b2. Perfil de flags por jogo: só no arquivo da versão; problema no perfil = flags de sempre
    {
        var gpEnv = new IsolatedEnvironment("PilotStrapGameProfile", tempBase);
        var gpConfig = new LauncherConfig { InstalledVersionHash = "version-gp" };
        gpConfig.UserCustomFlags["FFlagDebugSkyGray"] = "True";
        gpConfig.GameFlagProfiles =
        [
            new(10, "Jogo", "Treino"), new(11, "Sem arquivo", "Sumiu"), new(12, "Quebrado", "Quebrado"), new(13, "Fora", "../fora")
        ];
        PilotStrap.FreeStyle.Graphics.FlagProfiles.Save(gpEnv, "Treino", new Dictionary<string, string> { ["FIntDebugForceMSAASamples"] = "4", ["FFlagNaoExiste"] = "True" });
        File.WriteAllText(Path.Combine(PilotStrap.FreeStyle.Graphics.FlagProfiles.Folder(gpEnv), "Quebrado.json"), "isto não é json");
        var gpDir = gpEnv.GetVersionDirectory("version-gp");
        Directory.CreateDirectory(gpDir);
        new PilotStrap.FreeStyle.Policy.FreeStyleEditionPolicy().SanitizeAndPersist(gpEnv, gpConfig);
        var usual = File.ReadAllText(gpEnv.GetVersionClientAppSettingsPath("version-gp"));
        foreach (var place in new long?[] { null, 99, 11, 12, 13 })
        {
            Assert(PilotStrap.FreeStyle.Graphics.FreeStyleLaunchPrep.ApplyGameProfile(gpEnv, gpConfig, place, gpDir) is null
                   && File.ReadAllText(gpEnv.GetVersionClientAppSettingsPath("version-gp")) == usual, $"Jogo {place}: ficam as flags de sempre.");
        }

        Assert(PilotStrap.FreeStyle.Graphics.FreeStyleLaunchPrep.ApplyGameProfile(gpEnv, gpConfig, 10, gpDir) == "Treino", "Jogo com perfil usa o perfil.");
        var gpFlags = ClientAppSettingsManager.ReadRawFlags(gpEnv.GetVersionClientAppSettingsPath("version-gp"), out _);
        Assert(gpFlags["FIntDebugForceMSAASamples"] == "4" && !gpFlags.ContainsKey("FFlagDebugSkyGray") && !gpFlags.ContainsKey("FFlagNaoExiste") && gpFlags.ContainsKey("DFIntTaskSchedulerTargetFps"),
            "O perfil troca as suas flags, passa pela lista do Roblox e mantém o limite de FPS.");
        Assert(File.ReadAllText(gpEnv.StagingClientAppSettingsPath) == usual, "A tela continua mostrando as flags de sempre.");
        new PilotStrap.FreeStyle.Policy.FreeStyleEditionPolicy().SanitizeAndPersist(gpEnv, gpConfig);
        Assert(File.ReadAllText(gpEnv.GetVersionClientAppSettingsPath("version-gp")) == usual, "O próximo launch volta às flags de sempre.");
        ClientAppSettingsManager.SaveConfig(gpEnv, gpConfig);
        Assert(ClientAppSettingsManager.LoadConfig(gpEnv).GameFlagProfiles.SequenceEqual(gpConfig.GameFlagProfiles), "A escolha por jogo fica salva.");
    }

    // 20c. Atalho de jogo: nome seguro, argumentos certos, não troca arquivo de outro jogo
    Assert(GameShortcut.FileName("[UPD] Jogo: 1/2?", 7) == "[UPD] Jogo 12 - Roblox", GameShortcut.FileName("[UPD] Jogo: 1/2?", 7));
    Assert(GameShortcut.FileName(" .. ", 7) == "Jogo 7 - Roblox", "Nome só com pontos usa o número do jogo.");
    var desk = Directory.CreateDirectory(Path.Combine(tempBase, "desk")).FullName;
    var lnkA = await GameShortcut.CreateAsync(freeEnv, new RecentGame { PlaceId = "123", Name = "Jogo" }, Environment.ProcessPath!, desk);
    Assert(GameShortcut.ReadArguments(lnkA) == "roblox://experiences/start?placeId=123", "O atalho abre o jogo certo.");
    Assert(await GameShortcut.CreateAsync(freeEnv, new RecentGame { PlaceId = "123", Name = "Jogo" }, Environment.ProcessPath!, desk) == lnkA, "Repetir troca o mesmo atalho.");
    Assert(Path.GetFileName(await GameShortcut.CreateAsync(freeEnv, new RecentGame { PlaceId = "456", Name = "Jogo" }, Environment.ProcessPath!, desk)) == "Jogo - Roblox (2).lnk", "Outro jogo com o mesmo nome não apaga o primeiro.");
    var badShortcut = false;
    try { await GameShortcut.CreateAsync(freeEnv, new RecentGame { PlaceId = "1 --x", Name = "Jogo" }, Environment.ProcessPath!, desk); } catch (InvalidOperationException) { badShortcut = true; }
    Assert(badShortcut, "PlaceId que não é número não vira atalho.");
    var ico = GameShortcut.ToIcon(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
    Assert(ico[2] == 1 && BitConverter.ToInt32(ico, 14) == ico.Length - 22 && ico[22] == 0x89 && ico[23] == (byte)'P', "Ícone é um .ico com PNG dentro.");

    // 20d. Registro de erro: guarda os últimos 5 e não leva o nome do usuário
    Assert(PilotStrap.FreeStyle.ErrorReport.Scrub(@"C:\Users\joaozinho\x joaozinho", @"C:\Users\joaozinho", "joaozinho") == @"%USERPROFILE%\x (usuário)", "Nome do usuário sai do relatório.");
    for (int i = 0; i < 7; i++)
    {
        PilotStrap.FreeStyle.ErrorReport.Write(freeEnv, new InvalidOperationException($"erro-{i}"));
    }

    var diag = PilotStrap.FreeStyle.ErrorReport.Build(freeEnv, new LauncherConfig(), reshadeOn: false, "Cinema");
    Assert(diag.Contains("erro-6") && diag.Contains("erro-2") && !diag.Contains("erro-1") && diag.IndexOf("erro-6") < diag.IndexOf("erro-2"), "Só os 5 últimos erros, o mais novo primeiro.");
    Assert(!diag.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase), "Diagnóstico sem o nome do usuário.");

    // 20e. Backup: volta tudo igual, preserva o que é do PC e recusa arquivo estranho
    var backEnv = new IsolatedEnvironment("BackupTest", tempBase);
    ClientAppSettingsManager.SaveConfig(backEnv, new LauncherConfig { ZeroMsMode = false, InstalledVersionHash = "version-antiga", UserCustomFlags = { ["FFlagDebugSkyGray"] = "True" } });
    IntegrationStore.Save(backEnv, [new IntegrationApp { Name = "OBS", Path = @"C:\obs\obs64.exe" }]);
    PilotStrap.FreeStyle.Graphics.FlagProfiles.Save(backEnv, "Meu perfil", new Dictionary<string, string> { ["FFlagDebugSkyGray"] = "True" });
    var backHistory = new GameHistoryStore(backEnv);
    backHistory.Upsert(new RecentGame { PlaceId = "9", Name = "Meu jogo", LastJoinedUtc = t0 });
    backHistory.Save();
    var zipFull = Path.Combine(tempBase, "full.zip");
    var zipShare = Path.Combine(tempBase, "share.zip");
    PilotStrap.FreeStyle.SettingsBackup.Export(backEnv, zipFull, includeHistory: true);
    PilotStrap.FreeStyle.SettingsBackup.Export(backEnv, zipShare, includeHistory: false);
    Assert(!PilotStrap.FreeStyle.SettingsBackup.Read(zipShare).ContainsKey("History/recent-games.json"), "Backup para outra pessoa vai sem o histórico.");

    ClientAppSettingsManager.SaveConfig(backEnv, new LauncherConfig { ZeroMsMode = true, InstalledVersionHash = "version-nova" });
    IntegrationStore.Save(backEnv, []);
    PilotStrap.FreeStyle.Graphics.FlagProfiles.Delete(backEnv, "Meu perfil");
    PilotStrap.FreeStyle.Graphics.FlagProfiles.Save(backEnv, "Outro", new Dictionary<string, string>());
    File.Delete(backHistory.FilePath);
    var backFiles = PilotStrap.FreeStyle.SettingsBackup.Read(zipFull);
    Assert(PilotStrap.FreeStyle.SettingsBackup.Programs(backFiles) is [{ Name: "OBS" }], "Programas do backup aparecem para conferir.");
    var safety = PilotStrap.FreeStyle.SettingsBackup.Restore(backEnv, backFiles, includePrograms: false);
    var restored = ClientAppSettingsManager.LoadConfig(backEnv);
    Assert(!restored.ZeroMsMode && restored.UserCustomFlags.ContainsKey("FFlagDebugSkyGray"), "As opções do backup voltam.");
    Assert(restored.InstalledVersionHash == "version-nova", "A versão instalada do Roblox é a deste PC, não a do backup.");
    Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.List(backEnv) is ["Meu perfil"], "Os perfis ficam iguais aos do backup.");
    Assert(IntegrationStore.Load(backEnv).Count == 0, "Programas recusados não entram.");
    Assert(new GameHistoryStore(backEnv).Items is [{ PlaceId: "9" }], "O histórico volta.");
    PilotStrap.FreeStyle.SettingsBackup.Restore(backEnv, PilotStrap.FreeStyle.SettingsBackup.Read(safety), includePrograms: true);
    Assert(ClientAppSettingsManager.LoadConfig(backEnv).ZeroMsMode, "A cópia de segurança desfaz a restauração.");

    foreach (var (entryName, content) in new[]
             {
                 ("../fora.json", "{}"), ("Config/flag-profiles/../../x.json", "{}"), ("Config/flag-profiles/a:b.json", "{}"), ("Versions/x.dll", "MZ"),
                 ("Config/fps.json", "não é json"), ("Config/integrations.json", "[null]"), ("ReShade/reshade.json", "{\"PresetFileName\":null}"), ("Config/fps.json", new string(' ', 3_000_000) + "{}"),
                 ("Config/integrations.json", "[{\"Name\":\"a\",\"Path\":\"C:/a.exe\",\"Arguments\":\"\\u0000\"}]"), ("Config/integrations.json", "[{\"Name\":\"a\",\"Path\":\"C:/\\u202Egpj.exe\",\"Arguments\":\"\"}]"),
                 ("History/recent-games.json", "[{\"PlaceId\":\"1\",\"Name\":\"a\",\"PlaySeconds\":9223372036854775807}]"),
                 ("History/recent-games.json", "[" + string.Join(",", Enumerable.Range(1, 5).Select(n => $"{{\"PlaceId\":\"{n}\",\"Name\":\"a\",\"PlaySeconds\":3000000000}}")) + "]"),
                 ("Studio/Config/studio.json", "{\"Flags\":{\"FFlagA\":\"1\",\"fflaga\":\"2\"}}"), ("Config/launcher.json", "{\"RobloxLogRetentionDays\":2147483647}"),
                 ("Config/launcher.json", "{\"GameFlagProfiles\":[null]}"), ("Config/launcher.json", "{\"GameFlagProfiles\":[{\"PlaceId\":1,\"GameName\":\"a\",\"Profile\":\"../x\"}]}"),
                 ("History/recent-games.json", "[{\"PlaceId\":\"1\",\"Name\":\"a\",\"DaySeconds\":{\"2026-12-17\":9223372036854775807}}]")
             })
    {
        var badZip = Path.Combine(tempBase, "bad.zip");
        File.Copy(zipShare, badZip, overwrite: true);
        using (var z = ZipFile.Open(badZip, ZipArchiveMode.Update))
        {
            z.GetEntry(entryName)?.Delete();
            using var w = new StreamWriter(z.CreateEntry(entryName).Open());
            w.Write(content);
        }

        var refused = false;
        try { PilotStrap.FreeStyle.SettingsBackup.Read(badZip); } catch (InvalidDataException) { refused = true; }
        Assert(refused, $"Backup com {entryName} estranho deve ser recusado.");
    }

    Assert(!PilotStrap.FreeStyle.SettingsBackup.TurnsOnCleanup(backFiles, new LauncherConfig()), "Backup sem limpeza não avisa à toa.");
    ClientAppSettingsManager.SaveConfig(backEnv, new LauncherConfig { RobloxLogRetentionDays = 7 });
    PilotStrap.FreeStyle.SettingsBackup.Export(backEnv, Path.Combine(tempBase, "clean.zip"), includeHistory: false);
    Assert(PilotStrap.FreeStyle.SettingsBackup.TurnsOnCleanup(PilotStrap.FreeStyle.SettingsBackup.Read(Path.Combine(tempBase, "clean.zip")), new LauncherConfig()), "Backup que apaga logs avisa antes.");

    // Arquivo bloqueado no meio: volta tudo ao que era; backup que não dá para ler não apaga o anterior
    var busyBackupPath = IntegrationStore.FilePath(backEnv);
    IntegrationStore.Save(backEnv, [new IntegrationApp { Name = "Antes", Path = @"C:\antes.exe" }]);
    ClientAppSettingsManager.SaveConfig(backEnv, new LauncherConfig { ZeroMsMode = true });
    var beforeText = File.ReadAllText(backEnv.ConfigFilePath);
    var failed = false;
    using (new FileStream(busyBackupPath, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        try { PilotStrap.FreeStyle.SettingsBackup.Restore(backEnv, backFiles, includePrograms: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed = true; }
    }

    Assert(failed && File.ReadAllText(backEnv.ConfigFilePath) == beforeText && IntegrationStore.Load(backEnv) is [{ Name: "Antes" }], "Restauração que falha no meio volta ao estado anterior.");
    Assert(!Directory.EnumerateFiles(backEnv.RootDirectory, "*.part", SearchOption.AllDirectories).Any(), "Sem arquivo temporário esquecido.");
    var goodZip = File.ReadAllBytes(zipFull);
    File.WriteAllText(PilotStrap.FreeStyle.Performance.FpsPlanner.SettingsPath(backEnv), "quebrado");
    var exportRefused = false;
    try { PilotStrap.FreeStyle.SettingsBackup.Export(backEnv, zipFull, includeHistory: true); } catch (InvalidDataException) { exportRefused = true; }
    Assert(exportRefused && File.ReadAllBytes(zipFull).SequenceEqual(goodZip), "Exportar com arquivo quebrado não apaga o backup bom.");

    var imgZip = Path.Combine(tempBase, "img.zip");
    File.Copy(zipShare, imgZip);
    using (var z = ZipFile.Open(imgZip, ZipArchiveMode.Update))
    {
        using var w = new StreamWriter(z.CreateEntry("History/recent-games.json").Open());
        w.Write("[{\"PlaceId\":\"1\",\"Name\":\"a\",\"IconUrl\":\"https://tr.rbxcdn.com/i.png\",\"ThumbnailUrl\":\"https://espiao.example/t.png\"}]");
    }

    var imgJson = System.Text.Encoding.UTF8.GetString(PilotStrap.FreeStyle.SettingsBackup.Read(imgZip)["History/recent-games.json"]);
    Assert(imgJson.Contains("rbxcdn.com") && !imgJson.Contains("espiao"), "Imagem de fora do Roblox sai do backup.");

    backHistory.PauseSaving(true);
    var pausedText = File.ReadAllText(backHistory.FilePath);
    backHistory.Upsert(new RecentGame { PlaceId = "77", Name = "Tardio", LastJoinedUtc = t0 });
    backHistory.Save();
    Assert(File.ReadAllText(backHistory.FilePath) == pausedText, "Com a gravação pausada, o histórico restaurado não é trocado.");
    Assert(PilotStrap.FreeStyle.SaveErrors.IsFileProblem(new IOException("x", unchecked((int)0x80070070))), "Disco cheio vira aviso, não fecha o app.");

    File.WriteAllText(Path.Combine(tempBase, "nada.zip"), "x");
    var notZip = false;
    try { PilotStrap.FreeStyle.SettingsBackup.Read(Path.Combine(tempBase, "nada.zip")); } catch (InvalidDataException) { notZip = true; }
    Assert(notZip, "Arquivo que não é zip é recusado.");

    // 20f. Etapas do launch, erros com solução, programas por jogo, flags de outro launcher
    var steps = new PilotStrap.Core.UI.LaunchSteps();
    steps.Report("Verificando versão mais recente do Roblox...", TimeSpan.Zero);
    steps.Report("Baixando 1 de 9 MB", TimeSpan.FromSeconds(1));
    steps.Report("texto qualquer", TimeSpan.FromSeconds(2));
    steps.Report("Baixando 2 de 9 MB", TimeSpan.FromSeconds(3));
    var stepsText = steps.Describe(TimeSpan.FromSeconds(13), failed: true);
    Assert(stepsText.StartsWith("✓ Versão 1") && stepsText.EndsWith("✗ Download 12 s"), stepsText);

    Assert(PilotStrap.FreeStyle.LaunchErrors.Describe(new InvalidOperationException("x", new HttpRequestException("y"))).StartsWith("Sem conexão"), "Erro de rede embrulhado vira aviso de internet.");
    Assert(PilotStrap.FreeStyle.LaunchErrors.Describe(new IOException("x", new HttpRequestException("y", null, System.Net.HttpStatusCode.ServiceUnavailable))).Contains("503"), "Servidor fora do ar não culpa o PC.");
    Assert(PilotStrap.FreeStyle.LaunchErrors.Describe(new System.ComponentModel.Win32Exception(225)).Contains("antivírus"), "Bloqueio do antivírus tem aviso próprio.");
    Assert(PilotStrap.FreeStyle.LaunchErrors.Describe(new InvalidOperationException("raro")) == "Falha ao iniciar: raro", "Erro desconhecido continua aparecendo.");

    Assert(NearbyServerPicker.AnyPlaceId("roblox://experiences/start?placeId=55&gameInstanceId=abc") == 55 && NearbyServerPicker.AnyPlaceId(null) is null, "Jogo do link, com ou sem servidor escolhido.");
    Assert(NearbyServerPicker.AnyPlaceId("roblox-player:1+launchmode:play+placelauncherurl:" + Uri.EscapeDataString("https://x/?request=RequestGameJob&placeId=77&gameId=a")) == 77, "Jogo do link do site.");
    var perGameExe = Environment.ProcessPath!.Replace("PilotStrap.Tests.exe", "outro.exe");
    File.Copy(Environment.ProcessPath!, perGameExe, overwrite: true);
    IntegrationApp[] perGame = [new() { Name = "todos", Path = perGameExe }, new() { Name = "um", Path = perGameExe, PlaceId = 55 }];
    string Plan(long? place) => string.Join(",", IntegrationRunner.PlanStart(perGame, _ => false, place).Select(a => a.Name));
    Assert(Plan(55) == "todos,um" && Plan(77) == "todos" && Plan(null) == "todos", "Programa de um jogo só abre naquele jogo.");
    File.Delete(perGameExe);

    var otherApp = Path.Combine(tempBase, "outros");
    foreach (var (launcherName, flagsJson) in new[] { ("Fishstrap", "{\"FFlagDebugSkyGray\": true}"), ("Bloxstrap", "{}"), ("Estranho", "{\"A\": 1}") })
    {
        var dir = Directory.CreateDirectory(Path.Combine(otherApp, launcherName, "Modifications", "ClientSettings")).FullName;
        File.WriteAllText(Path.Combine(dir, "ClientAppSettings.json"), flagsJson);
    }

    Assert(PilotStrap.FreeStyle.Graphics.OtherLaunchers.Find(otherApp) is [{ Name: "Fishstrap" }], "Só launchers conhecidos e com flags.");

    // 21. Semeadura pelos logs do Roblox (teleports = várias entradas; agrupa por place)
    var fakeLogs = Path.Combine(tempBase, "roblox_logs");
    Directory.CreateDirectory(fakeLogs);
    File.WriteAllText(Path.Combine(fakeLogs, "0.1_20261201T100000Z_Player_ABC_last.log"),
        "2026-12-01T10:00:00.000Z,1,a,6 [FLog::Output] ! Joining game '11111111-2222-3333-4444-555555555555' place 111 at 10.0.0.1\n" +
        "2026-12-01T10:20:00.000Z,2,a,6 [FLog::Output] ! Joining game '11111111-2222-3333-4444-666666666666' place 222 at 10.0.0.2\n");
    File.WriteAllText(Path.Combine(fakeLogs, "0.1_20261201T110000Z_Player_DEF_last.log"),
        "2026-12-01T11:00:00.000Z,1,a,6 [FLog::Output] ! Joining game '11111111-2222-3333-4444-777777777777' place 111 at 10.0.0.3\n");
    File.WriteAllText(Path.Combine(fakeLogs, "0.1_20261201T120000Z_Studio_XYZ_last.log"),
        "2026-12-01T12:00:00.000Z,1,a,6 [FLog::Output] ! Joining game '11111111-2222-3333-4444-888888888888' place 999 at 10.0.0.9\n");
    var scanned = GameHistoryStore.ScanRobloxLogs(fakeLogs);
    Assert(scanned.Count == 2, $"Logs devem gerar 2 places distintos (ignora logs do Studio); obtido {scanned.Count}.");
    Assert(scanned[0].PlaceId == "111" && scanned[0].JobId.EndsWith("777777777777"), "Place repetido usa a entrada mais recente.");
    Assert(scanned[1].PlaceId == "222", "Ordem: mais recente primeiro.");
    Assert(RobloxActivityWatcher.ParseAllJoins("nada", "x", DateTimeOffset.UnixEpoch).Count == 0, "Sem entradas, lista vazia.");

    // 22. FreeStyle: FPS liso (um único limite igual no FastFlag e no menu do Roblox)
    var autoFps = new PilotStrap.FreeStyle.Performance.FreeStyleFpsSettings();
    Assert(autoFps.Mode == PilotStrap.FreeStyle.Performance.FpsMode.Auto, "O padrão do FreeStyle deve ser o modo Automático (taxa do monitor).");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(autoFps, 165) == 165, "Automático deve usar a taxa do monitor.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(autoFps, 59) == 60, "59 Hz (59,94) deve virar 60.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(autoFps, 143) == 144, "143 Hz deve virar 144.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(autoFps, 0) == PilotStrap.FreeStyle.Performance.FpsPlanner.FallbackRefreshRate,
        "Sem leitura do monitor, usa o padrão seguro.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(
               new PilotStrap.FreeStyle.Performance.FreeStyleFpsSettings { Mode = PilotStrap.FreeStyle.Performance.FpsMode.Fixed, FixedFps = 5000 }, 144) == 1000,
        "FPS fixo é limitado a 1000.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.ResolveTarget(
               new PilotStrap.FreeStyle.Performance.FreeStyleFpsSettings { Mode = PilotStrap.FreeStyle.Performance.FpsMode.Unlimited }, 144) == 9999,
        "Sem limite usa 9999 (o 'sem limite' do menu do Roblox).");
    var fpsChoices = PilotStrap.FreeStyle.Performance.FpsPlanner.BuildChoices(165);
    Assert(fpsChoices[0].Mode == PilotStrap.FreeStyle.Performance.FpsMode.Auto && fpsChoices[0].Label.Contains("165"), "Primeira opção deve ser o Automático com a taxa do monitor.");
    Assert(!fpsChoices.Any(c => c.Fps == 999), "A opção 999 (que causava oscilação com o menu) não deve existir.");

    foreach (var (target, expected) in new[] { (165, "165"), (9999, "9999"), (0, "240") })
    {
        var fsReport = freeStylePolicy.SanitizeAndPersist(freeEnv, new LauncherConfig { SelectedPreset = GraphicsPreset.Performance, TargetFps = target });
        var flags = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(freeEnv.StagingClientAppSettingsPath))!;
        Assert(flags["DFIntTaskSchedulerTargetFps"] == expected && fsReport.EffectiveTargetFps.ToString() == expected,
            $"FreeStyle com alvo {target} deve gravar DFIntTaskSchedulerTargetFps = {expected} (obtido {flags["DFIntTaskSchedulerTargetFps"]}).");
    }

    var fpsRoundTrip = new PilotStrap.FreeStyle.Performance.FreeStyleFpsSettings { Mode = PilotStrap.FreeStyle.Performance.FpsMode.Fixed, FixedFps = 144 };
    PilotStrap.FreeStyle.Performance.FpsPlanner.Save(freeEnv, fpsRoundTrip);
    var fpsLoaded = PilotStrap.FreeStyle.Performance.FpsPlanner.Load(freeEnv);
    Assert(fpsLoaded.Mode == PilotStrap.FreeStyle.Performance.FpsMode.Fixed && fpsLoaded.FixedFps == 144, "Preferência de FPS deve persistir em Config\\fps.json.");

    var gbsPath = Path.Combine(tempBase, "GlobalBasicSettings_13.xml");
    File.WriteAllText(gbsPath, "<roblox><Item class=\"UserGameSettings\"><Properties><int name=\"FramerateCap\">240</int></Properties></Item></roblox>");
    Assert(!PilotStrap.FreeStyle.Performance.FpsPlanner.EnsureMenuCap(165, syncEnabled: false, gbsPath) && File.ReadAllText(gbsPath).Contains(">240<"),
        "Com a sincronização desligada, o limite do menu do Roblox não é alterado.");
    Assert(PilotStrap.FreeStyle.Performance.FpsPlanner.EnsureMenuCap(9999, syncEnabled: true, gbsPath) && File.ReadAllText(gbsPath).Contains(">9999<"),
        "Com a sincronização ligada, o limite do menu recebe o mesmo valor do FastFlag.");

    // 23. FreeStyle: visuais só com FastFlags que o Roblox aceita (allowlist oficial)
    foreach (var visualPreset in Enum.GetValues<PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset>())
    {
        var vflags = PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.GetFlags(visualPreset);
        Assert(vflags.Count > 0, $"Visual {visualPreset} deve ter flags.");
        foreach (var key in vflags.Keys)
        {
            Assert(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags.Contains(key),
                $"Visual {visualPreset} usa {key}, que o Roblox ignora (fora da allowlist).");
        }
    }

    Assert(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.GetFlags(PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.CinemaPlus)["FIntDebugForceMSAASamples"] == "8",
        "Cinema ++ usa antialiasing 8x.");
    Assert(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.MenuQualityLevel(PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.CinemaPlus) == 10
           && PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.MenuQualityLevel(PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.Performance) is null,
        "Cinema/Cinema ++ sobem a qualidade do menu para 10; Performance não mexe na do jogador.");
    Assert(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.FromCorePreset(GraphicsPreset.Cinema2) == PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.Cinema,
        "Preset antigo Cinema 2 migra para Cinema.");

    var ignoredEnv = new IsolatedEnvironment("PilotStrapFreeStyleAllowlistTest", tempBase);
    PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.Save(ignoredEnv,
        new PilotStrap.FreeStyle.Graphics.FreeStyleVisualSettings { Preset = PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.CinemaPlus });
    var ignoredCfg = new LauncherConfig { TargetFps = 165 };
    ignoredCfg.UserCustomFlags["FFlagDebugSkyGray"] = "True";
    ignoredCfg.UserCustomFlags["FFlagDisablePostFx"] = "True";
    var allowReport = freeStylePolicy.SanitizeAndPersist(ignoredEnv, ignoredCfg);
    var allowFlags = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ignoredEnv.StagingClientAppSettingsPath))!;
    Assert(allowFlags["FFlagDebugSkyGray"] == "True" && !allowFlags.ContainsKey("FFlagDisablePostFx"),
        "Flags aceitas pelo Roblox entram; as ignoradas são descartadas.");
    Assert(allowReport.RemovedBlacklistedFlags.Any(f => f.StartsWith("FFlagDisablePostFx")), "Flag ignorada deve aparecer no relatório.");
    Assert(allowFlags["FIntDebugForceMSAASamples"] == "8", "O visual salvo (Cinema ++) deve ser usado pela política do FreeStyle.");

    var qualityXml = Path.Combine(tempBase, "gbs_quality.xml");
    File.WriteAllText(qualityXml, "<roblox><Item class=\"UserGameSettings\"><Properties><int name=\"GraphicsQualityLevel\">5</int><token name=\"SavedQualityLevel\">2</token></Properties></Item></roblox>");
    Assert(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.TrySetMenuQuality(10, qualityXml), "Qualidade do menu deve ser gravada.");
    var qualityText = File.ReadAllText(qualityXml);
    Assert(qualityText.Contains("<token name=\"SavedQualityLevel\">10</token>") && qualityText.Contains("<int name=\"GraphicsQualityLevel\">21</int>"),
        "Qualidade 10 do menu = SavedQualityLevel 10 e GraphicsQualityLevel 21.");
    Assert(File.Exists(qualityXml + ".bak"), "Backup do GlobalBasicSettings antes de mexer.");

    // 24. DLDSR: detecção das resoluções do driver e sessão temporária (sem tocar na tela real)
    var nativeMode = new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(1920, 1080, 165);
    var driverModes = new[]
    {
        new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(1280, 720, 165),
        nativeMode,
        new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(2560, 1440, 165),
        new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(2560, 1440, 60),
        new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(2880, 1620, 165),
        new PilotStrap.FreeStyle.Graphics.DisplayModeInfo(2560, 1600, 165)
    };
    var superModes = PilotStrap.FreeStyle.Graphics.DisplayModes.FindSuperResolutionModes(driverModes, nativeMode);
    Assert(superModes.Count == 2 && superModes[0].Width == 2560 && superModes[1].Width == 2880,
        "DLDSR = resoluções maiores, mesma proporção e mesma taxa (2560×1440 e 2880×1620).");
    Assert(PilotStrap.FreeStyle.Graphics.DisplayModes.PickDefault(superModes, nativeMode)!.Width == 2880, "Padrão do DLDSR é o fator 2,25x.");
    Assert(superModes[1].Describe(nativeMode).Contains("2,25x"), "Rótulo do fator em português.");
    Assert(PilotStrap.FreeStyle.Graphics.FreeStyleLaunchPrep.ResolveDldsrMode(
               new PilotStrap.FreeStyle.Graphics.FreeStyleVisualSettings { DldsrWidth = 2560, DldsrHeight = 1440 }, driverModes, nativeMode)!.Width == 2560,
        "A resolução DLDSR escolhida pelo jogador tem prioridade.");
    Assert(PilotStrap.FreeStyle.Graphics.DisplayModes.FindSuperResolutionModes(new[] { nativeMode }, nativeMode).Count == 0,
        "Sem DLDSR ligado no driver, nenhuma resolução extra.");

    var applied = new List<string>();
    var marker = Path.Combine(tempBase, "dldsr", "dldsr-active.json");
    var session = new PilotStrap.FreeStyle.Graphics.DldsrSession(marker, m => { applied.Add($"apply {m.Width}"); return true; }, () => applied.Add("restore"));
    Assert(session.Begin(superModes[1]) && session.IsActive && applied.SequenceEqual(new[] { "apply 2880" }), "Begin troca a resolução e cria o marcador.");
    session.OnRobloxState(robloxRunning: false);
    Assert(session.IsActive, "Antes do Roblox abrir (dentro do prazo), a resolução DLDSR fica.");
    session.OnRobloxState(robloxRunning: true);
    session.OnRobloxState(robloxRunning: false);
    Assert(!session.IsActive && applied.Last() == "restore", "Quando o Roblox fecha, a resolução volta e o marcador some.");

    var crashed = new PilotStrap.FreeStyle.Graphics.DldsrSession(marker, _ => true, () => applied.Add("restore-crash"));
    crashed.Begin(superModes[0]);
    var afterCrash = new PilotStrap.FreeStyle.Graphics.DldsrSession(marker, _ => true, () => applied.Add("restore-recovered"));
    Assert(!afterCrash.RecoverIfNeeded(robloxRunning: true) && afterCrash.IsActive, "Com o Roblox aberto, a recuperação espera.");
    Assert(afterCrash.RecoverIfNeeded(robloxRunning: false) && !afterCrash.IsActive && applied.Last() == "restore-recovered",
        "Se o app caiu com DLDSR ligado, a próxima abertura restaura a resolução.");

    var timeout = new PilotStrap.FreeStyle.Graphics.DldsrSession(marker, _ => true, () => applied.Add("restore-timeout")) { StartupGrace = TimeSpan.FromMinutes(3) };
    timeout.Begin(superModes[0]);
    timeout.OnRobloxState(robloxRunning: false, DateTimeOffset.UtcNow.AddMinutes(4));
    Assert(!timeout.IsActive && applied.Last() == "restore-timeout", "Se o Roblox nunca abrir, a resolução volta depois do prazo.");

    var failing = new PilotStrap.FreeStyle.Graphics.DldsrSession(Path.Combine(tempBase, "dldsr2", "m.json"), _ => false, () => applied.Add("x"));
    Assert(!failing.Begin(superModes[0]) && !failing.IsActive, "Se o Windows recusar a resolução, nada fica pendente.");

    Assert(PilotStrap.FreeStyle.Graphics.NvidiaTools.IsRtx("NVIDIA GeForce RTX 4060") && !PilotStrap.FreeStyle.Graphics.NvidiaTools.IsRtx("NVIDIA GeForce GTX 1660")
           && !PilotStrap.FreeStyle.Graphics.NvidiaTools.IsNvidia("AMD Radeon RX 7600"), "Detecção de placa NVIDIA/RTX pelo nome.");

    // 25. FreeStyle: aviso de atualização pelas releases "freestyle-v*" (ignora Leagues, rascunho e pré-lançamento)
    {
        Assert(UC.ParseTag("freestyle-v1.5.1") == new Version(1, 5, 1) && UC.ParseTag("v1.3.0") is null
               && UC.ParseTag("freestyle-v2.0.0-beta") is null && UC.ParseTag(null) is null && UC.ParseTag("freestyle-vX") is null,
            "Só tags freestyle-vX.Y.Z contam como versão do FreeStyle.");

        var releasesJson = """
            [
              {"tag_name":"freestyle-v1.7.0","html_url":"https://github.com/guto00000/PilotStrap/releases/tag/freestyle-v1.7.0","draft":true,"prerelease":false},
              {"tag_name":"freestyle-v1.6.5-beta","html_url":"https://github.com/guto00000/PilotStrap/releases/tag/freestyle-v1.6.5-beta","draft":false,"prerelease":true},
              {"tag_name":"v9.0.0","html_url":"https://github.com/guto00000/PilotStrap/releases/tag/v9.0.0","draft":false,"prerelease":false},
              {"tag_name":"freestyle-v1.6.0","html_url":"https://github.com/guto00000/PilotStrap/releases/tag/freestyle-v1.6.0","draft":false,"prerelease":false,"published_at":"2026-12-02T10:00:00Z"},
              {"tag_name":"freestyle-v1.9.0","html_url":"https://evil.example/freestyle-v1.9.0","draft":false,"prerelease":false},
              {"tag_name":"freestyle-v1.5.1","html_url":"https://github.com/guto00000/PilotStrap/releases/tag/freestyle-v1.5.1","draft":false,"prerelease":false}
            ]
            """;
        var releases = UC.ParseReleases(releasesJson);
        Assert(releases.Count == 5, "Release com link fora do repositório oficial é descartada.");
        var update = UC.PickUpdate(releases, new Version(1, 5, 1));
        Assert(update is not null && update.Version == new Version(1, 6, 0) && update.ReleaseUrl.EndsWith("/freestyle-v1.6.0", StringComparison.Ordinal),
            $"Atualização = maior release FreeStyle publicada (obtido {update?.Version}); ignora rascunho, beta e tags da Leagues.");
        Assert(UC.PickUpdate(releases, new Version(1, 6, 0)) is null, "Na versão mais nova, não há aviso.");
        Assert(UC.ParseReleases("{\"message\":\"API rate limit exceeded\"}").Count == 0, "Resposta de erro da API não quebra.");
    }

    // 26. FreeStyle: voltar ao último servidor (só PlaceId numérico + JobId GUID viram deep link)
    {
        var job = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
        Assert(PilotStrap.FreeStyle.Play.RejoinPlanner.BuildRejoinUri("606849621", job)
               == "roblox://experiences/start?placeId=606849621&gameInstanceId=3f2504e0-4f89-11d3-9a0c-0305e82c3301",
            "Deep link de reentrada no mesmo servidor.");
        Assert(PilotStrap.FreeStyle.Play.RejoinPlanner.BuildRejoinUri("606849621", "x\" --malicioso") is null
               && PilotStrap.FreeStyle.Play.RejoinPlanner.BuildRejoinUri("abc", job) is null
               && PilotStrap.FreeStyle.Play.RejoinPlanner.BuildRejoinUri("-5", job) is null
               && PilotStrap.FreeStyle.Play.RejoinPlanner.BuildRejoinUri("1", null) is null,
            "Dados inválidos nunca viram argumento do Roblox.");

        var last = PilotStrap.FreeStyle.Play.RejoinPlanner.PickLastServer(new[]
        {
            new RecentGame { PlaceId = "1", Name = "Antigo", LastJobId = job, LastJoinedUtc = DateTimeOffset.UtcNow.AddHours(-5) },
            new RecentGame { PlaceId = "2", Name = "Sem servidor", LastJobId = null, LastJoinedUtc = DateTimeOffset.UtcNow },
            new RecentGame { PlaceId = "3", Name = "Recente", LastJobId = job, LastJoinedUtc = DateTimeOffset.UtcNow.AddMinutes(-3) }
        });
        Assert(last?.Name == "Recente", "Reentrar usa o jogo mais recente que tem servidor válido.");
        Assert(PilotStrap.FreeStyle.Play.RejoinPlanner.PickLastServer(Array.Empty<RecentGame>()) is null, "Sem histórico, sem botão.");

        // Cards: o botão Reentrar só aparece quando a edição pede (FreeStyle) e o jogo tem servidor válido.
        var withServer = new RecentGame { PlaceId = "3", Name = "Recente", LastJobId = job };
        Assert(new PilotStrap.Core.UI.RecentGameCard(withServer, _ => { }, _ => { }).CanRejoin, "Card do FreeStyle com JobId mostra Reentrar.");
        Assert(!new PilotStrap.Core.UI.RecentGameCard(withServer, _ => { }).CanRejoin, "Sem ação de reentrar (Leagues), o botão não aparece.");
        Assert(!new PilotStrap.Core.UI.RecentGameCard(new RecentGame { PlaceId = "3", LastJobId = "lixo" }, _ => { }, _ => { }).CanRejoin, "JobId inválido não mostra Reentrar.");
    }

    // 27. Download do Roblox resistente a rede ruim (servidor falso: espelho fora do ar, erro 500, MD5 corrompido, download travado)
    {
        const string mA = "https://espelho-a.test/", mB = "https://espelho-b.test/";
        const string hash = "version-0123456789abcdef";

        byte[] MakeZip(string entryName, string content)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var w = new StreamWriter(zip.CreateEntry(entryName).Open());
                w.Write(content);
            }

            return ms.ToArray();
        }

        var appZip = MakeZip("RobloxPlayerBeta.exe", "exe-falso");
        var fontsZip = MakeZip("arial.ttf", "fonte");
        var skyZip = MakeZip("sky512_bk.tex", "ceu");
        string Md5Of(byte[] b) => Convert.ToHexString(MD5.HashData(b));
        var manifest = $"v0\nRobloxApp.zip\n{Md5Of(appZip)}\n{appZip.Length}\n1\ncontent-fonts.zip\n{Md5Of(fontsZip)}\n{fontsZip.Length}\n1\ncontent-sky.zip\n{Md5Of(skyZip)}\n{skyZip.Length}\n1\n";

        int appHits = 0, fontHits = 0, skyHits = 0;
        var fake = new FakeHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://clientsettingscdn.", StringComparison.Ordinal))
            {
                return FakeHttpHandler.Status(500);
            }

            if (url.StartsWith("https://clientsettings.", StringComparison.Ordinal))
            {
                return FakeHttpHandler.Text($"{{\"clientVersionUpload\":\"{hash}\"}}");
            }

            if (url.StartsWith(mA, StringComparison.Ordinal))
            {
                return FakeHttpHandler.Status(503); // espelho A fora do ar
            }

            var name = url[mB.Length..];
            return name switch
            {
                "versionStudio" => FakeHttpHandler.Text("version-studio"),
                $"{hash}-rbxPkgManifest.txt" => FakeHttpHandler.Text(manifest),
                $"{hash}-RobloxApp.zip" => Interlocked.Increment(ref appHits) == 1 ? FakeHttpHandler.Status(500) : FakeHttpHandler.Bytes(appZip),
                $"{hash}-content-fonts.zip" => Interlocked.Increment(ref fontHits) == 1 ? FakeHttpHandler.Bytes(new byte[] { 1, 2, 3 }) : FakeHttpHandler.Bytes(fontsZip),
                $"{hash}-content-sky.zip" => Interlocked.Increment(ref skyHits) == 1 ? FakeHttpHandler.Stalled() : FakeHttpHandler.Bytes(skyZip),
                _ => FakeHttpHandler.Status(404)
            };
        });

        var dlEnv = new IsolatedEnvironment("PilotStrapDownloadTest", tempBase);
        using var client = new RobloxDeploymentClient(fake, new[] { mA, mB }, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(300));
        var gotHash = client.GetLatestVersionHashAsync().GetAwaiter().GetResult();
        Assert(gotHash == hash, "Versão: endpoint com CDN fora do ar cai no endpoint normal.");

        var dlReports = new ListProgress<(string Status, double Progress)>();
        var exe = client.EnsureVersionInstalledAsync(dlEnv, hash, dlReports).GetAwaiter().GetResult();
        Assert(dlReports.Items.All(r => r.Progress is >= 0 and <= 1), "Progresso sempre entre 0 e 1, mesmo com tentativas desfeitas.");
        var lastPkg = dlReports.Items.Last(r => r.Status.Contains("pacotes"));
        var totalMb = ((appZip.Length + fontsZip.Length + skyZip.Length) / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Assert(lastPkg.Status.StartsWith($"Baixando {totalMb} de {totalMb} MB") && lastPkg.Status.EndsWith("(3/3 pacotes)") && lastPkg.Progress > 0.95,
            $"No fim, bytes baixados = total do manifesto (as tentativas que falharam não contam). Obtido: '{lastPkg.Status}' {lastPkg.Progress}.");
        Assert(client.PreferredMirror == mB, "Escolhe o espelho que respondeu (A estava fora do ar).");
        Assert(File.Exists(exe) && RobloxDeploymentClient.IsVersionComplete(dlEnv, hash), "Instala mesmo com erro 500, pacote corrompido e download travado.");
        Assert(appHits == 2 && fontHits == 2 && skyHits == 2, $"Cada falha é tentada de novo (app {appHits}, fontes {fontHits}, céu {skyHits}).");
        Assert(File.Exists(Path.Combine(dlEnv.GetVersionDirectory(hash), "content", "fonts", "arial.ttf")), "Pacote de fontes extraído na pasta certa.");
        Assert(!Directory.EnumerateFiles(dlEnv.DownloadsDirectory).Any(), "Zips apagados depois da instalação (nada de ~230 MB guardados).");

        // Pré-download: só deixa os pacotes prontos, não mexe na versão instalada, e o launch não baixa de novo
        {
            var preEnv = new IsolatedEnvironment("PilotStrapPredownload", tempBase);
            void FakeInstall(IsolatedEnvironment target)
            {
                var dir = target.GetVersionDirectory("version-velha");
                Directory.CreateDirectory(dir);
                foreach (var f in new[] { "RobloxPlayerBeta.exe", "AppSettings.xml", RobloxDeploymentClient.CompletionMarkerFileName })
                {
                    File.WriteAllText(Path.Combine(dir, f), "x");
                }
            }

            FakeInstall(preEnv);
            File.WriteAllText(Path.Combine(preEnv.DownloadsDirectory, "version-abandonada-RobloxApp.zip"), "x");
            RobloxDeploymentClient NewClient() => new(fake, new[] { mB }, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(300));
            var preStart = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
            var preConfig = new LauncherConfig { InstalledVersionHash = "version-velha" };
            var pre = new RobloxPredownloader(preEnv, preConfig, preStart, NewClient, () => true);
            pre.Tick(robloxRunning: false, launching: false, preStart.AddSeconds(5));
            Assert(!pre.IsRunning, "Logo ao abrir, espera: o jogador pode estar clicando em Jogar.");
            pre.Tick(robloxRunning: true, launching: false, preStart.AddMinutes(1));
            pre.Tick(robloxRunning: false, launching: true, preStart.AddMinutes(1));
            preConfig.PredownloadRoblox = false;
            pre.Tick(robloxRunning: false, launching: false, preStart.AddMinutes(1));
            Assert(!pre.IsRunning && Directory.GetFiles(preEnv.DownloadsDirectory).Length == 1, "Jogo aberto, launch em andamento ou opção desligada: não baixa.");
            preConfig.PredownloadRoblox = true;
            pre.Tick(robloxRunning: false, launching: false, preStart.AddMinutes(1));
            Assert(SpinWait.SpinUntil(() => !pre.IsRunning, 10_000), "O pré-download termina.");
            Assert(Directory.GetFiles(preEnv.DownloadsDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { $"{hash}-RobloxApp.zip", $"{hash}-content-fonts.zip", $"{hash}-content-sky.zip" }), "Pacotes prontos, sem sobra de versão abandonada.");
            Assert(RobloxDeploymentClient.IsVersionComplete(preEnv, "version-velha") && !Directory.Exists(preEnv.GetVersionDirectory(hash)), "A versão instalada continua no lugar.");

            var hitsBefore = (appHits, fontHits, skyHits);
            using var preClient = NewClient();
            preClient.EnsureVersionInstalledAsync(preEnv, hash).GetAwaiter().GetResult();
            Assert(hitsBefore == (appHits, fontHits, skyHits) && RobloxDeploymentClient.IsVersionComplete(preEnv, hash), "O launch instala sem baixar de novo.");
            Assert(Directory.GetFiles(preEnv.DownloadsDirectory).Length == 0, "Depois de instalar, os pacotes somem.");

            // Falha inesperada fica no registro de erros e não chega ao launch
            var broken = new RobloxPredownloader(InstalledEnv("Broken"), preConfig, preStart, () => throw new System.ComponentModel.Win32Exception(5), () => true);
            broken.Tick(robloxRunning: false, launching: false, preStart.AddMinutes(1));
            Assert(broken.StopAsync().Wait(5_000), "Erro no pré-download não derruba a abertura do jogo.");
            IsolatedEnvironment InstalledEnv(string name)
            {
                var created = new IsolatedEnvironment("PilotStrapPredownload" + name, tempBase);
                FakeInstall(created);
                return created;
            }

            // Cancelar no meio de um download parado não deixa arquivo pela metade e não trava o launch
            var stuckEnv = InstalledEnv("Stuck");
            var stuckHandler = new FakeHttpHandler(r => r.RequestUri!.ToString() switch
            {
                var u when u.Contains("clientsettings") => FakeHttpHandler.Text($"{{\"clientVersionUpload\":\"{hash}\"}}"),
                var u when u.EndsWith("rbxPkgManifest.txt") => FakeHttpHandler.Text(manifest),
                var u when u.EndsWith("versionStudio") => FakeHttpHandler.Text("x"),
                _ => FakeHttpHandler.Stalled()
            });
            var stuck = new RobloxPredownloader(stuckEnv, preConfig, preStart, () => new(stuckHandler, new[] { mB }, TimeSpan.FromMilliseconds(5), TimeSpan.FromMinutes(5)), () => true);
            stuck.Tick(robloxRunning: false, launching: false, preStart.AddMinutes(1));
            Assert(SpinWait.SpinUntil(() => Directory.GetFiles(stuckEnv.DownloadsDirectory, "*.part").Length == 1, 10_000), "O download começou.");
            Assert(stuck.StopAsync().Wait(5_000) && !stuck.IsRunning && Directory.GetFiles(stuckEnv.DownloadsDirectory).Length == 0, "Parar é rápido e limpo.");
            stuck.Tick(robloxRunning: false, launching: false, DateTimeOffset.UtcNow);
            Assert(!stuck.IsRunning, "Depois de parar para um launch, não recomeça no ciclo seguinte.");
        }

        var deadClient = new RobloxDeploymentClient(new FakeHttpHandler(_ => FakeHttpHandler.Status(503)), new[] { mA }, TimeSpan.FromMilliseconds(1));
        bool failedCleanly = false;
        try { deadClient.EnsureVersionInstalledAsync(new IsolatedEnvironment("PilotStrapDownloadDead", tempBase), hash).GetAwaiter().GetResult(); }
        catch (IOException) { failedCleanly = true; }
        deadClient.Dispose();
        Assert(failedCleanly, "Sem nenhum espelho no ar, o erro é claro (IOException) em vez de travar.");
    }

    // 29. DownloadMeter: bytes, velocidade na janela recente, tempo restante e limite de reportes
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var meter = new DownloadMeter(100L * 1048576, () => now);
        Assert(meter.Describe() == "Baixando 0,0 de 100 MB", $"Sem dados ainda, sem velocidade: '{meter.Describe()}'.");
        meter.Add(0);
        now = now.AddSeconds(1); meter.Add(10L * 1048576);
        now = now.AddSeconds(1); meter.Add(10L * 1048576);
        Assert(Math.Abs(meter.BytesPerSecond - 10L * 1048576) < 1, $"10 MB/s (obtido {meter.BytesPerSecond}).");
        Assert(meter.Describe() == "Baixando 20,0 de 100 MB · 10,0 MB/s · ~8 s", $"Texto: '{meter.Describe()}'.");
        now = now.AddSeconds(10); meter.Add(10L * 1048576);
        Assert(meter.BytesPerSecond < 4L * 1048576, "Velocidade é da janela recente (amostras antigas saem).");
        meter.Add(-10L * 1048576);
        Assert(meter.DownloadedBytes == 20L * 1048576, "Tentativa desfeita volta os bytes.");
        meter.Add(500L * 1048576);
        Assert(meter.DownloadedBytes == meter.TotalBytes && meter.Fraction == 1, "Nunca passa de 100%.");
        Assert(meter.ShouldReport() && !meter.ShouldReport(), "No máximo um reporte a cada 250 ms.");
        now = now.AddMilliseconds(300);
        Assert(meter.ShouldReport(), "Depois de 250 ms reporta de novo.");
        Assert(DownloadMeter.FormatEta(TimeSpan.FromSeconds(95)) == "1 min 35 s" && DownloadMeter.FormatEta(TimeSpan.FromHours(2)) == "mais de 1 h",
            "Tempo restante legível.");
        Assert(new DownloadMeter(0).Fraction == 0, "Manifesto sem tamanhos não divide por zero.");
    }

    // 30. FreeStyle: arquivo travado vira aviso em português; erro de rede não é confundido com isso
    {
        var lockedPath = Path.Combine(tempBase, "travado", "ClientAppSettings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(lockedPath)!);
        File.WriteAllText(lockedPath, "{}");
        Exception? lockErr = null;
        using (new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { File.WriteAllText(lockedPath, "{\"x\":1}"); } catch (Exception ex) { lockErr = ex; }
        }

        Assert(lockErr is IOException && PilotStrap.FreeStyle.SaveErrors.IsFileProblem(lockErr), $"Arquivo aberto por outro processo = problema de arquivo ({lockErr?.GetType().Name} {lockErr?.HResult:X}).");
        var lockMsg = PilotStrap.FreeStyle.SaveErrors.Describe(lockErr!);
        Assert(lockMsg == "Não salvou: ClientAppSettings.json bloqueado. Feche o Roblox e repita." && lockMsg.Length <= 76, $"Aviso cita o arquivo: '{lockMsg}'.");
        Assert(PilotStrap.FreeStyle.SaveErrors.IsFileProblem(new UnauthorizedAccessException(@"Access to the path 'C:\x\launcher.json' is denied."))
               && PilotStrap.FreeStyle.SaveErrors.Describe(new UnauthorizedAccessException(@"Access to the path 'C:\x\launcher.json' is denied.")).Contains("launcher.json"),
            "Sem permissão = problema de arquivo, com o nome do arquivo.");
        Assert(!PilotStrap.FreeStyle.SaveErrors.IsFileProblem(new IOException("Não foi possível baixar RobloxApp.zip depois de 4 tentativas.")),
            "Falha de download (IOException genérica) não vira aviso de arquivo travado.");
        Assert(!PilotStrap.FreeStyle.SaveErrors.IsFileProblem(new InvalidOperationException("bug")), "Bug de verdade não é escondido.");
        Assert(PilotStrap.FreeStyle.SaveErrors.Describe(new IOException("sem caminho", unchecked((int)0x80070020))).Contains("arquivo bloqueado"),
            "Sem caminho na mensagem, aviso genérico.");
    }

    // 28. FreeStyle: allowlist de FastFlags ao vivo (formato do Roblox, cache, sem rede e lista que encolheu)
    {
        static string SettingsJson(params string[] allowed) =>
            JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["applicationSettings"] = new Dictionary<string, string>
                {
                    ["DFStringAllowedPublicFlags"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                        JsonSerializer.Serialize(new { Signature = "abc123", Allowed = allowed })))
                }
            });

        var LA = typeof(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist);
        var allowParsed = PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.ParseSettingsResponse(SettingsJson("FFlagDebugSkyGray", "DFIntTextureQualityOverride"));
        Assert(allowParsed is { Count: 2 } && allowParsed.Contains("fflagdebugskygray"), "Lê o base64 {Signature, Allowed} do Roblox (sem diferenciar maiúsculas).");
        Assert(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.ParseSettingsResponse(SettingsJson("FFlagOk", "rm -rf /")) is null,
            "Nome de flag inválido = resposta inteira descartada.");
        Assert(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.ParseSettingsResponse(SettingsJson()) is null, "Lista vazia é descartada.");
        Assert(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.ParseSettingsResponse("{\"applicationSettings\":{\"DFStringAllowedPublicFlags\":\"%%%\"}}") is null,
            "Base64 inválido é descartado.");
        Assert(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.ParseSettingsResponse("<html>") is null, "Resposta que não é JSON é descartada.");

        var liveEnv = new IsolatedEnvironment("PilotStrapLiveAllowlist", tempBase);
        var live = new PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist(liveEnv);
        Assert(live.Current().Source == PilotStrap.FreeStyle.Graphics.AllowlistSource.BuiltIn
               && live.Current().Flags.Count == PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags.Count,
            "Sem cópia salva, usa a lista fixa.");

        var offline = live.RefreshAsync(handler: new FakeHttpHandler(_ => throw new HttpRequestException("sem rede"))).GetAwaiter().GetResult();
        Assert(offline.Source == PilotStrap.FreeStyle.Graphics.AllowlistSource.BuiltIn, "Sem rede, continua na lista fixa e não lança.");

        // O Roblox tirou o MSAA e o SkyGray da lista: o visual perde só o MSAA, a flag do jogador sai e os dois vão para o relatório.
        var shrunk = PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags
            .Where(f => f is not "FIntDebugForceMSAASamples" and not "FFlagDebugSkyGray").ToArray();
        int calls = 0;
        var handler = new FakeHttpHandler(req =>
        {
            calls++;
            Assert(req.RequestUri!.Host == "clientsettingscdn.roblox.com", "Só busca no domínio oficial do Roblox.");
            return FakeHttpHandler.Text(SettingsJson(shrunk));
        });
        var fetched = live.RefreshAsync(handler: handler).GetAwaiter().GetResult();
        Assert(fetched.Source == PilotStrap.FreeStyle.Graphics.AllowlistSource.Live && fetched.Flags.Count == shrunk.Length && calls == 1,
            "Busca a lista do Roblox e salva a cópia.");
        live.RefreshAsync(handler: handler).GetAwaiter().GetResult();
        Assert(calls == 1, "Dentro de 24 h não busca de novo (usa a cópia salva).");
        live.RefreshAsync(force: true, handler: new FakeHttpHandler(_ => FakeHttpHandler.Status(500))).GetAwaiter().GetResult();
        Assert(live.Current().Flags.Count == shrunk.Length, "Erro do servidor não apaga a cópia salva.");

        PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.Save(liveEnv,
            new PilotStrap.FreeStyle.Graphics.FreeStyleVisualSettings { Preset = PilotStrap.FreeStyle.Graphics.FreeStyleVisualPreset.Cinema });
        var liveCfg = new LauncherConfig { TargetFps = 144 };
        liveCfg.UserCustomFlags["FFlagDebugSkyGray"] = "True";
        var liveReport = freeStylePolicy.SanitizeAndPersist(liveEnv, liveCfg);
        var liveFlags = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(liveEnv.StagingClientAppSettingsPath))!;
        Assert(!liveFlags.ContainsKey("FIntDebugForceMSAASamples") && !liveFlags.ContainsKey("FFlagDebugSkyGray")
               && liveFlags["DFIntTextureQualityOverride"] == "3",
            "A política usa a lista do Roblox: o que saiu dela não vai para o JSON, o resto do visual continua.");
        Assert(liveReport.RemovedBlacklistedFlags.Any(f => f.StartsWith("FIntDebugForceMSAASamples") && f.Contains("visual"))
               && liveReport.RemovedBlacklistedFlags.Any(f => f.StartsWith("FFlagDebugSkyGray")),
            "Flags que saíram da lista aparecem no relatório.");

        File.WriteAllText(PilotStrap.FreeStyle.Graphics.LiveFlagAllowlist.CachePath(liveEnv),
            "{\"fetchedAtUtc\":\"2026-01-01T00:00:00Z\",\"allowed\":[\"FFlagOk\",\"bad name\"]}");
        Assert(live.Current().Source == PilotStrap.FreeStyle.Graphics.AllowlistSource.BuiltIn, "Cópia salva adulterada é ignorada (volta para a lista fixa).");

        // A Leagues não usa a allowlist ao vivo.
        Assert(!typeof(LeaguesHardcodedPolicy).Assembly.GetReferencedAssemblies().Any(a => a.Name == LA.Assembly.GetName().Name),
            "A Leagues não referencia o FreeStyle (allowlist ao vivo é só do FreeStyle).");
    }

    // 31. Configurações: atalhos de teclado e última página (as duas edições; só interface)
    {
        var K = System.Windows.Input.Key.D1;
        var ctrl = System.Windows.Input.ModifierKeys.Control;
        var shift = System.Windows.Input.ModifierKeys.Shift;
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(K, ctrl, 3, 7) == 0, "Ctrl+1 abre a 1ª página.");
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(System.Windows.Input.Key.NumPad7, ctrl, 0, 7) == 6, "Ctrl+7 do teclado numérico abre a 7ª.");
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(System.Windows.Input.Key.D8, ctrl, 0, 7) is null, "Ctrl+8 com 7 páginas não faz nada.");
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(K, System.Windows.Input.ModifierKeys.None, 0, 7) is null, "Tecla 1 sem Ctrl continua digitando (caixas de texto).");
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(K, ctrl | System.Windows.Input.ModifierKeys.Alt, 0, 7) is null, "Ctrl+Alt (AltGr) não é atalho.");
        Assert(PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(System.Windows.Input.Key.Tab, ctrl, 6, 7) == 0
               && PilotStrap.Core.UI.SettingsNavigation.ResolveShortcut(System.Windows.Input.Key.Tab, ctrl | shift, 0, 7) == 6,
            "Ctrl+Tab e Ctrl+Shift+Tab dão a volta no menu.");

        var navState = Path.Combine(tempBase, "nav", "ui-state.json");
        var navKeys = new[] { "home", "graphics", "audit" };
        Assert(PilotStrap.Core.UI.SettingsNavigation.LoadLastPage(navState, navKeys) is null, "Sem arquivo: abre no Início.");
        PilotStrap.Core.UI.SettingsNavigation.SaveLastPage(navState, "graphics");
        Assert(PilotStrap.Core.UI.SettingsNavigation.LoadLastPage(navState, navKeys) == "graphics", "Última página volta ao reabrir.");
        PilotStrap.Core.UI.SettingsNavigation.SaveLastPage(navState, "reshade");
        Assert(PilotStrap.Core.UI.SettingsNavigation.LoadLastPage(navState, navKeys) is null, "Página que a edição não tem (ex.: ReShade na Leagues) é ignorada.");
        File.WriteAllText(navState, "{ isso nao e json");
        Assert(PilotStrap.Core.UI.SettingsNavigation.LoadLastPage(navState, navKeys) is null, "Arquivo corrompido não quebra a janela.");
    }

    // 32. Aviso "Salvo": um por janela (gravações seguidas só trocam o texto), não pega clique
    {
        Exception? toastError = null;
        var toastThread = new Thread(() =>
        {
            try
            {
                var host = new System.Windows.Controls.Grid();
                host.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
                host.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
                PilotStrap.Core.UI.PilotToast.Show(host, "primeiro");
                PilotStrap.Core.UI.PilotToast.Show(host, "segundo");
                PilotStrap.Core.UI.PilotToast.Show(host, "erro", isError: true);
                Assert(host.Children.Count == 1, $"Um só aviso por janela (obtido {host.Children.Count}).");
                Assert(PilotStrap.Core.UI.PilotToast.LastMessage(host) == "erro", "Aviso mostra a última mensagem.");
                var toast = (System.Windows.FrameworkElement)host.Children[0];
                Assert(!toast.IsHitTestVisible && System.Windows.Controls.Grid.GetRowSpan(toast) == 2, "Aviso cobre a janela sem bloquear cliques.");
                Assert(PilotStrap.FreeStyle.MainWindow.SavedToastText.Length <= 60, "Texto do aviso curto (cabe sem reticências).");
            }
            catch (Exception ex) { toastError = ex; }
        });
        toastThread.SetApartmentState(ApartmentState.STA);
        toastThread.Start();
        toastThread.Join();
        if (toastError is not null) { throw toastError; }
    }

    // 33. Busca nas configurações: sem acento/maiúscula, todas as palavras, título antes de descrição
    {
        var srch = new[]
        {
            new PilotStrap.Core.UI.SearchEntry("Limite de FPS", "Travado na taxa do monitor", "graphics", "Gráficos", null),
            new PilotStrap.Core.UI.SearchEntry("Céu cinza neutro", "Troca o céu por cinza", "graphics", "Gráficos", null),
            new PilotStrap.Core.UI.SearchEntry("Mostrar o strap e o jogo no Discord", "Rich Presence", "discord", "Discord & Integrações", null),
            new PilotStrap.Core.UI.SearchEntry("Usar o mesmo limite no menu do Roblox", "o FPS fica pulando", "graphics", "Gráficos", null)
        };
        Assert(PilotStrap.Core.UI.SettingsSearch.Normalize("  Céu  CINZA ") == "ceu cinza", "Normaliza acento, maiúscula e espaços.");
        Assert(PilotStrap.Core.UI.SettingsSearch.Search(srch, "ceu").Select(e => e.Title).SequenceEqual(new[] { "Céu cinza neutro" }), "Busca sem acento acha \"Céu\".");
        var fpsHits = PilotStrap.Core.UI.SettingsSearch.Search(srch, "fps").Select(e => e.Title).ToList();
        Assert(fpsHits.Count == 2 && fpsHits[0] == "Limite de FPS", $"Título com a palavra vem antes de quem só tem na descrição ({string.Join(" | ", fpsHits)}).");
        Assert(PilotStrap.Core.UI.SettingsSearch.Search(srch, "discord rich").Single().PageKey == "discord", "Várias palavras: todas precisam aparecer.");
        Assert(!PilotStrap.Core.UI.SettingsSearch.Search(srch, "   ").Any() && !PilotStrap.Core.UI.SettingsSearch.Search(srch, "xyzzy").Any(), "Busca vazia ou sem resultado não quebra.");
    }

    // 34. Progresso na barra de tarefas: normal durante o preparo, some em 100%, valores fora da faixa cortados
    {
        var tbN = System.Windows.Shell.TaskbarItemProgressState.Normal;
        var tbNone = System.Windows.Shell.TaskbarItemProgressState.None;
        Assert(PilotStrap.Core.UI.TaskbarProgress.Map(0.42) == (tbN, 0.42), "42% aparece na barra de tarefas.");
        Assert(PilotStrap.Core.UI.TaskbarProgress.Map(1.0).State == tbNone && PilotStrap.Core.UI.TaskbarProgress.Map(double.NaN).State == tbNone, "100% (ou NaN) limpa o ícone.");
        Assert(PilotStrap.Core.UI.TaskbarProgress.Map(-0.5) == (tbN, 0.0), "Valor negativo é cortado em 0.");
    }

    // 35. Editor de FastFlags do FreeStyle: só nomes da allowlist, valor conferido pelo tipo, importar/exportar
    {
        var cfe = PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Import("x", new HashSet<string>()); // JSON inválido
        Assert(cfe.Accepted.Count == 0 && cfe.Ignored.Single().Reason.Contains("JSON"), "Texto que não é JSON não importa nada.");
        var cfeAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FFlagDebugSkyGray", "DFIntCSGLevelOfDetailSwitchingDistance", "FStringDebugGraphicsPreference", "DFIntTaskSchedulerTargetFps"
        };
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("fflagdebugskygray", "1", cfeAllowed, out var cfeName, out var cfeVal) is null
               && cfeName == "FFlagDebugSkyGray" && cfeVal == "True", "Nome volta para a grafia da lista e 1 vira True.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlagDebugSkyGray", "talvez", cfeAllowed, out _, out _) is { } cfeE1 && cfeE1.Contains("True ou False"), "Flag liga/desliga recusa outro valor.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("DFIntCSGLevelOfDetailSwitchingDistance", " 250 ", cfeAllowed, out _, out var cfeNum) is null && cfeNum == "250", "Número é aceito e normalizado.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("DFIntCSGLevelOfDetailSwitchingDistance", "2.5", cfeAllowed, out _, out _) is not null, "Número quebrado é recusado em flag Int.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlagNaoExiste", "True", cfeAllowed, out _, out _) is { } cfeE2 && cfeE2.Contains("não está na lista"), "Flag fora da allowlist é recusada.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("DFIntTaskSchedulerTargetFps", "500", cfeAllowed, out _, out _) is { } cfeE3 && cfeE3.Contains("Gráficos"), "O FPS continua só na página Gráficos.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FStringDebugGraphicsPreference", "a\nb", cfeAllowed, out _, out _) is not null, "Texto com quebra de linha é recusado.");

        var cfeImp = PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Import(
            "{ \"FFlagDebugSkyGray\": true, \"DFIntCSGLevelOfDetailSwitchingDistance\": 0, // comentário\n \"FFlagForaDaLista\": \"True\", \"FStringDebugGraphicsPreference\": \"D3D11\", \"DFIntTaskSchedulerTargetFps\": 9999, }",
            cfeAllowed);
        Assert(cfeImp.Accepted.Count == 3 && cfeImp.Accepted["FFlagDebugSkyGray"] == "True" && cfeImp.Accepted["DFIntCSGLevelOfDetailSwitchingDistance"] == "0",
            $"Importa bool/número/texto, aceita comentário e vírgula sobrando ({cfeImp.Accepted.Count}).");
        Assert(cfeImp.Ignored.Select(i => i.Name).SequenceEqual(new[] { "FFlagForaDaLista", "DFIntTaskSchedulerTargetFps" }), "Fora da lista e FPS reservado vão para ignoradas.");

        var cfeJson = PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Export(cfeImp.Accepted);
        Assert(cfeJson.IndexOf("DFInt", StringComparison.Ordinal) < cfeJson.IndexOf("FFlag", StringComparison.Ordinal), "Exportar sai em ordem alfabética.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Import(cfeJson, cfeAllowed).Accepted.Count == 3, "O que é exportado volta igual no importar.");

        var cfeSug = PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Suggest("graphics", cfeAllowed);
        Assert(cfeSug.SequenceEqual(new[] { "FStringDebugGraphicsPreference" }), "Sugestões acham o texto no meio do nome.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Suggest("dfint", cfeAllowed)[0] == "DFIntCSGLevelOfDetailSwitchingDistance", "Quem começa com o texto vem primeiro.");
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.KindOf("FLogNetwork") == PilotStrap.FreeStyle.Graphics.FlagValueKind.Number, "FLog é número.");
    }

    // 36. Ícone na bandeja (FreeStyle): só com o Roblox aberto; link do servidor só com PlaceId/JobId válidos
    {
        Assert(!PilotStrap.FreeStyle.Play.TrayPlanner.Plan(false, null).Visible, "Roblox fechado: sem ícone na bandeja.");
        var trOut = PilotStrap.FreeStyle.Play.TrayPlanner.Plan(true, null);
        Assert(trOut.Visible && trOut.ShareLink is null && trOut.Header.Contains("fora de partida"), "Roblox aberto no menu: ícone sem link.");
        var trJob = Guid.NewGuid().ToString();
        var trIn = PilotStrap.FreeStyle.Play.TrayPlanner.Plan(true,
            new ServerSessionInfo("606849621", trJob, "1.2.3.4", "x.log", DateTimeOffset.UtcNow, GameName: "Jailbreak"));
        Assert(trIn.Header == "Jogando: Jailbreak" && trIn.Tooltip.Contains("Jailbreak"), "Em partida: mostra o nome do jogo.");
        Assert(trIn.ShareLink == $"https://www.roblox.com/games/start?placeId=606849621&gameInstanceId={trJob}", $"Link do servidor no formato do site ({trIn.ShareLink}).");
        Assert(PilotStrap.FreeStyle.Play.TrayPlanner.BuildShareLink("abc", trJob) is null && PilotStrap.FreeStyle.Play.TrayPlanner.BuildShareLink("1", "nao-guid") is null, "PlaceId/JobId inválidos não geram link.");
        var trLong = PilotStrap.FreeStyle.Play.TrayPlanner.Plan(true,
            new ServerSessionInfo("1", trJob, "", "", DateTimeOffset.UtcNow, GameName: new string('A', 300)));
        Assert(trLong.Tooltip.Length <= PilotStrap.FreeStyle.Play.TrayPlanner.MaxTooltip, "Dica da bandeja cabe no limite do Windows.");
    }

    // 37. Integrações (FreeStyle): só .exe com caminho completo, sem repetir, sem Roblox/PilotStrap; salva e relê
    {
        var igDir = Path.Combine(tempBase, "integracoes");
        Directory.CreateDirectory(igDir);
        var igExe = Path.Combine(igDir, "MeuApp.exe");
        File.WriteAllBytes(igExe, new byte[] { 0x4D, 0x5A });
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.Validate("MeuApp.exe") is not null, "Caminho relativo é recusado.");
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.Validate(Path.Combine(igDir, "script.bat")) is { } igE1 && igE1.Contains(".exe"), "Só .exe.");
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.Validate(Path.Combine(igDir, "RobloxPlayerBeta.exe")) is not null, "O próprio Roblox não entra na lista.");
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.Validate(Path.Combine(igDir, "Sumiu.exe")) is { } igE2 && igE2.Contains("não existe"), "Arquivo que não existe é recusado.");

        var igList = new List<PilotStrap.FreeStyle.Play.IntegrationApp>();
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.TryAdd(igList, igExe) is null && igList[0].Name == "MeuApp" && igList[0].CloseWithRoblox, "Adiciona com o nome do arquivo e 'fechar junto' ligado.");
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.TryAdd(igList, igExe.ToUpperInvariant()) is { } igE3 && igE3.Contains("já está"), "Não repete o mesmo programa.");

        var igEnv = new IsolatedEnvironment("PilotStrapTestIntegrations", Path.Combine(tempBase, "ig-env"));
        igEnv.EnsureDirectories();
        igList[0].Arguments = "--minimized";
        PilotStrap.FreeStyle.Play.IntegrationStore.Save(igEnv, igList);
        var igBack = PilotStrap.FreeStyle.Play.IntegrationStore.Load(igEnv);
        Assert(igBack.Count == 1 && igBack[0].Arguments == "--minimized" && igBack[0].Path == igExe, "Salva e relê a lista.");
        File.WriteAllText(PilotStrap.FreeStyle.Play.IntegrationStore.FilePath(igEnv), "{ quebrado");
        Assert(PilotStrap.FreeStyle.Play.IntegrationStore.Load(igEnv).Count == 0, "Arquivo quebrado vira lista vazia (não derruba o app).");

        var igPlan = PilotStrap.FreeStyle.Play.IntegrationRunner.PlanStart(new[]
        {
            new PilotStrap.FreeStyle.Play.IntegrationApp { Path = igExe },
            new PilotStrap.FreeStyle.Play.IntegrationApp { Path = Path.Combine(igDir, "Sumiu.exe") }
        }, path => false);
        Assert(igPlan.Count == 1 && igPlan[0].Path == igExe, "Só abre o que existe.");
        Assert(PilotStrap.FreeStyle.Play.IntegrationRunner.PlanStart(new[] { new PilotStrap.FreeStyle.Play.IntegrationApp { Path = igExe } }, path => true).Count == 0,
            "Programa que já está aberto não abre de novo.");
    }

    // 38. Ajustes de flags (aba FFlags, estilo Voidstrap) e perfis de flags (estilo Froststrap)
    {
        var twAll = PilotStrap.FreeStyle.Graphics.FlagTweaks.All;
        Assert(twAll.SelectMany(t => t.Touched).All(PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags.Contains),
            "Todo ajuste usa só flags da allowlist fixa.");
        Assert(twAll.All(t => t.Choices[0].Flags.Values.All(v => v.Length == 0)), "A escolha 0 de todo ajuste é o padrão (não grava nada).");
        Assert(PilotStrap.FreeStyle.Graphics.FlagTweaks.Available(new HashSet<string> { "FFlagDebugSkyGray" }).Single().Title == "Céu cinza neutro",
            "Ajuste com flag fora da allowlist em uso some.");

        var twRender = twAll.First(t => t.Title == "Motor gráfico");
        var twUser = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["FFlagDebugSkyGray"] = "True" };
        Assert(PilotStrap.FreeStyle.Graphics.FlagTweaks.CurrentChoice(twRender, twUser) == 0, "Sem flags do ajuste = Do visual.");
        PilotStrap.FreeStyle.Graphics.FlagTweaks.Apply(twRender, 2, twUser); // Vulkan
        Assert(twUser["FFlagDebugGraphicsPreferVulkan"] == "True" && twUser["FFlagDebugGraphicsPreferD3D11"] == "False" && twUser["FFlagDebugSkyGray"] == "True",
            "Vulkan desliga o D3D11 do visual e não mexe nas outras flags.");
        Assert(PilotStrap.FreeStyle.Graphics.FlagTweaks.CurrentChoice(twRender, twUser) == 2, "Escolha gravada é reconhecida de volta.");
        PilotStrap.FreeStyle.Graphics.FlagTweaks.Apply(twRender, 3, twUser); // OpenGL
        Assert(!twUser.ContainsKey("FFlagDebugGraphicsPreferVulkan") && twUser["FFlagDebugGraphicsPreferOpenGL"] == "True", "Trocar de motor apaga o anterior.");
        twUser["FFlagDebugGraphicsPreferD3D11"] = "True";
        Assert(PilotStrap.FreeStyle.Graphics.FlagTweaks.CurrentChoice(twRender, twUser) == -1, "Combinação feita no editor = Personalizado.");
        PilotStrap.FreeStyle.Graphics.FlagTweaks.Apply(twRender, 0, twUser);
        Assert(twUser.Count == 1 && PilotStrap.FreeStyle.Graphics.FlagTweaks.CurrentChoice(twRender, twUser) == 0, "Do visual apaga as flags do ajuste.");
        var twSky = twAll.First(t => t.Title == "Céu cinza neutro");
        Assert(twSky.IsToggle && PilotStrap.FreeStyle.Graphics.FlagTweaks.CurrentChoice(twSky, new Dictionary<string, string> { ["fflagdebugskygray"] = "true" }) == 1,
            "Liga/desliga vira switch e confere sem diferenciar maiúsculas.");

        Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.CleanName("  Treino 1 ") == "Treino 1", "Nome de perfil é aparado.");
        Assert(new[] { "", "..\\x", "a/b", "a.b", new string('a', 41) }.All(n => PilotStrap.FreeStyle.Graphics.FlagProfiles.CleanName(n) is null),
            "Nome de perfil com caminho, ponto ou longo demais é recusado.");
        var pfEnv = new IsolatedEnvironment("PilotStrapFreeStyleProfileTest", tempBase);
        PilotStrap.FreeStyle.Graphics.FlagProfiles.Save(pfEnv, "Treino", new Dictionary<string, string> { ["FFlagDebugSkyGray"] = "True" });
        File.WriteAllText(Path.Combine(PilotStrap.FreeStyle.Graphics.FlagProfiles.Folder(pfEnv), "Mexido.json"), "{\"FFlagForaDaLista\": \"True\", \"FIntDebugForceMSAASamples\": 4}");
        var pfLoaded = PilotStrap.FreeStyle.Graphics.FlagProfiles.Load(pfEnv, "Mexido", PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags);
        Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.List(pfEnv).SequenceEqual(new[] { "Mexido", "Treino" })
               && pfLoaded.Accepted.Count == 1 && pfLoaded.Ignored.Single().Name == "FFlagForaDaLista",
            "Perfil salva, lista e, ao carregar, passa pela allowlist.");
        PilotStrap.FreeStyle.Graphics.FlagProfiles.Delete(pfEnv, "Mexido");
        Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.List(pfEnv).SequenceEqual(new[] { "Treino" }), "Apagar perfil some da lista.");
    }

    // 39. Roblox Studio (bootstrapper completo) e código de perfil PS1-...
    {
        Assert(PackageDirectoryMap.ResolveRelativeDirectory("RobloxApp.zip") == "" && PackageDirectoryMap.ResolveRelativeDirectory("RobloxStudio.zip") is null,
            "Mapa do jogo continua o mesmo e não conhece pacotes do Studio.");
        foreach (var (pkg, dir) in new[] { ("RobloxStudio.zip", ""), ("Libraries.zip", ""), ("BuiltInPlugins.zip", "BuiltInPlugins"), ("ApplicationConfig.zip", "ApplicationConfig"), ("shaders.zip", "shaders") })
        {
            Assert(PackageDirectoryMap.ResolveRelativeDirectory(pkg, PackageDirectoryMap.Studio) == dir, $"Studio extrai {pkg} em '{dir}'.");
        }
        Assert(PackageDirectoryMap.ResolveRelativeDirectory("RobloxApp.zip", PackageDirectoryMap.Studio) is null, "Studio não extrai o exe do jogo.");
        Assert(RobloxBinary.Studio.VersionEndpoints.All(u => u.EndsWith("/WindowsStudio64")) && RobloxBinary.Player.VersionEndpoints.All(u => u.EndsWith("/WindowsPlayer"))
               && RobloxDeploymentClient.VersionEndpoints.SequenceEqual(RobloxBinary.Player.VersionEndpoints),
            "Cada binário consulta a própria versão; o padrão segue sendo o jogo.");

        var stMain = new IsolatedEnvironment("PilotStrapFreeStyleStudioTest", tempBase);
        var stEnv = PilotStrap.FreeStyle.Studio.StudioSupport.CreateEnvironment(stMain);
        Assert(stEnv.RootDirectory == Path.Combine(stMain.RootDirectory, "Studio") && stEnv.VersionsDirectory != stMain.VersionsDirectory,
            "Studio fica numa subpasta com Versions próprio (limpeza do jogo não apaga o Studio).");

        var stB = PilotStrap.FreeStyle.Studio.StudioSupport.BuildArguments;
        Assert(stB("roblox-studio:1+launchmode:edit+task:EditPlace").SequenceEqual(new[] { "roblox-studio:1+launchmode:edit+task:EditPlace" })
               && stB("roblox-studio-auth:abc").Count == 1, "Link do Studio vai inteiro.");
        var stPlace = Path.Combine(tempBase, "mapa teste.rbxl");
        File.WriteAllText(stPlace, "x");
        Assert(stB(stPlace).SequenceEqual(new[] { "-task", "EditFile", "-localPlaceFile", stPlace }), "Arquivo .rbxl abre com -task EditFile.");
        Assert(stB(null).Count == 0 && stB("-script evil") .Count == 0 && stB("x.rbxl").Count == 0 && stB(stPlace + "\n-x").Count == 0
               && stB(Path.Combine(tempBase, "naoexiste.rbxl")).Count == 0, "Lixo, caminho relativo ou inexistente abre o Studio vazio.");

        var stS = new PilotStrap.FreeStyle.Studio.StudioSettings { InstalledVersionHash = "version-abc" };
        Assert(PilotStrap.FreeStyle.Studio.StudioSupport.PickInstalledVersion(stS, true, true) == "version-abc"
               && PilotStrap.FreeStyle.Studio.StudioSupport.PickInstalledVersion(stS, true, false) is null
               && PilotStrap.FreeStyle.Studio.StudioSupport.PickInstalledVersion(stS, false, true) is null,
            "Com o Studio aberto usa a versão instalada; senão consulta a nova.");

        stS.Flags["FFlagQualquerCoisaDoStudio"] = "True";
        PilotStrap.FreeStyle.Studio.StudioSupport.Save(stEnv, stS);
        Assert(PilotStrap.FreeStyle.Studio.StudioSupport.Load(stEnv).Flags["fflagqualquercoisadostudio"] == "True", "Flags do Studio salvam e voltam (sem diferenciar maiúsculas).");

        var none = new HashSet<string>();
        Assert(PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlagForaDaLista", "True", none, out _, out _) is not null
               && PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlagForaDaLista", "True", none, out _, out _, anyValidName: true) is null
               && PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlag Com Espaco", "True", none, out _, out _, anyValidName: true) is not null
               && PilotStrap.FreeStyle.Graphics.CustomFlagEditor.Validate("FFlagX", "talvez", none, out _, out _, anyValidName: true) is not null,
            "No Studio qualquer nome bem formado entra, mas o valor ainda é conferido.");

        Assert(ProtocolHandlerRegistrar.StudioCommand("C:\\p\\PilotStrap.exe") == "\"C:\\p\\PilotStrap.exe\" --studio \"%1\"", "Comando do protocolo do Studio.");
        Assert(PilotStrap.FreeStyle.MainWindow.DescribeHandler("\"C:\\x y\\Voidstrap.exe\" -studio \"%1\"") == "Voidstrap"
               && PilotStrap.FreeStyle.MainWindow.DescribeHandler("C:\\b\\Bloxstrap.exe %1") == "Bloxstrap", "Nome do programa que abre o Studio hoje.");
        Assert(LaunchArguments.ValueAfter(new[] { "--studio", "roblox-studio:1" }, "--studio") == "roblox-studio:1"
               && LaunchArguments.ValueAfter(new[] { "--studio" }, "--studio") is null, "Valor depois de --studio.");

        var scFlags = new Dictionary<string, string> { ["FFlagDebugSkyGray"] = "True", ["FIntDebugForceMSAASamples"] = "4" };
        var scCode = PilotStrap.FreeStyle.Graphics.FlagProfiles.ToShareCode(scFlags);
        var scBack = PilotStrap.FreeStyle.Graphics.FlagProfiles.FromShareCode("  " + scCode + "\n", PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags);
        Assert(scCode.StartsWith("PS1-") && !scCode.Contains('=') && !scCode.Contains('+') && !scCode.Contains('/')
               && scBack.Accepted.Count == 2 && scBack.Accepted["FIntDebugForceMSAASamples"] == "4", "Código PS1 vai e volta (base64url, aceita espaço em volta).");
        var scForeign = PilotStrap.FreeStyle.Graphics.FlagProfiles.ToShareCode(new Dictionary<string, string> { ["FFlagForaDaLista"] = "True" });
        Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.FromShareCode(scForeign, PilotStrap.FreeStyle.Graphics.FreeStyleVisualProfiles.RobloxAllowedFlags).Accepted.Count == 0
               && PilotStrap.FreeStyle.Graphics.FlagProfiles.FromShareCode(scForeign, none, anyValidName: true).Accepted.Count == 1,
            "Código do jogo passa pela allowlist; no Studio aceita qualquer nome.");
        Assert(new[] { null, "", "PS1-", "PS1-!!!", "XX1-abc", scCode[..^4] }.All(c => PilotStrap.FreeStyle.Graphics.FlagProfiles.FromShareCode(c, none, true).Accepted.Count == 0),
            "Código vazio, quebrado ou de outro prefixo não importa nada (sem exceção).");
        using (var bombMs = new MemoryStream())
        {
            using (var z = new DeflateStream(bombMs, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                z.Write(System.Text.Encoding.UTF8.GetBytes("{\"FFlagA\":\"" + new string('1', 200_000) + "\"}"));
            }

            var bomb = "PS1-" + Convert.ToBase64String(bombMs.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            Assert(PilotStrap.FreeStyle.Graphics.FlagProfiles.FromShareCode(bomb, none, true).Accepted.Count == 0, "Código que descomprime demais é recusado.");
        }
    }

    // Miniplayer do Spotify: reconhece o app da Store e o instalador clássico, e nada além disso.
    Assert(PilotStrap.FreeStyle.Play.SpotifyNowPlaying.IsSpotify("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")
           && PilotStrap.FreeStyle.Play.SpotifyNowPlaying.IsSpotify("Spotify.exe")
           && !PilotStrap.FreeStyle.Play.SpotifyNowPlaying.IsSpotify("chrome.exe")
           && !PilotStrap.FreeStyle.Play.SpotifyNowPlaying.IsSpotify(null), "Miniplayer só pega a sessão de mídia do Spotify.");
    {
        var spT0 = new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
        var song = new PilotStrap.FreeStyle.Play.NowPlaying("A", "B", "C", true, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(3), spT0);
        Assert(song.PositionNow(spT0.AddSeconds(15)) == TimeSpan.FromSeconds(45), "Tocando: a posição anda com o relógio.");
        Assert((song with { IsPlaying = false }).PositionNow(spT0.AddSeconds(15)) == TimeSpan.FromSeconds(30), "Pausado: a posição fica parada.");
        Assert(song.PositionNow(spT0.AddMinutes(10)) == TimeSpan.FromMinutes(3) && song.Progress(spT0.AddMinutes(10)) == 1, "A posição nunca passa do fim da música.");
        Assert((song with { Duration = TimeSpan.Zero }).Progress(spT0) == 0, "Sem duração informada, a barra fica vazia.");
        Assert(PilotStrap.FreeStyle.Play.NowPlaying.Clock(TimeSpan.FromSeconds(83)) == "1:23"
               && PilotStrap.FreeStyle.Play.NowPlaying.Clock(TimeSpan.FromSeconds(3723)) == "1:02:03", "Relógio m:ss (e h:mm:ss em faixa longa).");
    }

    // 40. Modo 0ms (FreeStyle): servidor fora do país e programa pesado avisam uma vez; pico curto e servidor perto não
    {
        Assert(PilotStrap.FreeStyle.Play.ZeroMsMode.IsFar("Frankfurt am Main, Hesse, DE", "BR"), "Frankfurt é longe do Brasil.");
        Assert(!PilotStrap.FreeStyle.Play.ZeroMsMode.IsFar("Osasco, São Paulo, BR", "BR"), "Osasco é perto do Brasil.");
        Assert(!PilotStrap.FreeStyle.Play.ZeroMsMode.IsFar(null, "BR") && !PilotStrap.FreeStyle.Play.ZeroMsMode.IsFar("Frankfurt", "BR"), "Sem país conhecido: não avisa.");
        Assert(!PilotStrap.FreeStyle.Play.ZeroMsMode.IsFar("Frankfurt am Main, Hesse, DE", "FR"), "País vizinho na Europa não conta como longe.");

        var zmFar = new ServerSessionInfo("606849621", "job-1", "1.2.3.4", "x.log", DateTimeOffset.UtcNow, ServerLocation: "Frankfurt am Main, Hesse, DE");
        var zmNear = zmFar with { JobId = "job-2", ServerLocation = "Osasco, São Paulo, BR" };
        var zm = new PilotStrap.FreeStyle.Play.ZeroMsMode("BR", cores: 10);
        Assert(zm.Check(zmFar with { ServerLocation = null }, [], TimeSpan.Zero).Count == 0, "Cidade ainda não resolvida: espera.");
        Assert(zm.Check(zmFar, [], TimeSpan.FromSeconds(5)).Single().Text.Contains("Frankfurt"), "Servidor longe avisa com a cidade.");
        Assert(zm.Check(zmFar, [], TimeSpan.FromSeconds(10)).Count == 0, "O mesmo servidor não avisa duas vezes.");
        Assert(zm.Check(zmFar with { JobId = "job-3" }, [], TimeSpan.FromSeconds(15)).Count == 1, "Caiu longe de novo em outro servidor: avisa de novo.");
        Assert(zm.Check(null, [], TimeSpan.FromSeconds(20)).Count == 0 && zm.Check(zmFar with { JobId = "job-3" }, [], TimeSpan.FromSeconds(25)).Count == 1, "Saiu e voltou ao mesmo servidor longe: avisa de novo.");

        // 10 núcleos e leitura a cada 5 s: 50 s de CPU por leitura = 100%.
        static PilotStrap.FreeStyle.Play.CpuSample[] Cpu(double heavy, double light, string name = "GTA6") =>
            [new(1, name, TimeSpan.FromSeconds(heavy)), new(2, "Discord", TimeSpan.FromSeconds(light))];
        zm = new PilotStrap.FreeStyle.Play.ZeroMsMode("BR", cores: 10);
        Assert(zm.Check(zmNear, Cpu(1000, 10), TimeSpan.FromSeconds(0)).Count == 0, "A primeira leitura não tem com o que comparar.");
        Assert(zm.Check(zmNear, Cpu(1025, 11), TimeSpan.FromSeconds(5)).Count == 0 && zm.Check(zmNear, Cpu(1050, 12), TimeSpan.FromSeconds(10)).Count == 0, "Pico curto não avisa.");
        var zmHeavy = zm.Check(zmNear, Cpu(1075, 13), TimeSpan.FromSeconds(15)).Single();
        Assert(zmHeavy.Text.Contains("GTA6") && zmHeavy.Text.Contains("50"), $"Programa pesado avisa com nome e uso ({zmHeavy.Text}).");
        Assert(zm.Check(zmNear, Cpu(1100, 14), TimeSpan.FromSeconds(20)).Count == 0, "O mesmo programa não avisa duas vezes na partida.");
        Assert(zm.Check(null, [], TimeSpan.FromSeconds(25)).Count == 0 && zm.Check(zmNear, Cpu(2000, 15), TimeSpan.FromSeconds(30)).Count == 0, "Fora de partida zera a medição.");
        Assert(zm.Check(zmNear, Cpu(1, 16, "Outro"), TimeSpan.FromSeconds(35)).Count == 0, "PID reaproveitado por outro programa não conta.");
        Assert(PilotStrap.FreeStyle.Play.ZeroMsMode.ReadCpu().Count > 0, "Lê a CPU dos programas abertos.");
        Assert(new LauncherConfig().ZeroMsMode, "Modo 0ms vem ligado.");
    }

    // 41. Modo 0ms: servidor perto (só troca pedido de servidor público qualquer; sem achado ou com erro, link intacto)
    {
        const string deep = "roblox://experiences/start?placeId=606849621";
        static string Site(string query) => "roblox-player:1+launchmode:play+gameinfo:TICKET+placelauncherurl:"
            + Uri.EscapeDataString("https://www.roblox.com/Game/PlaceLauncher.ashx?" + query) + "+robloxLocale:pt_br+channel:";
        var site = Site("request=RequestGame&browserTrackerId=1&placeId=606849621&isPlayTogetherGame=false&joinAttemptOrigin=PlayButton");

        Assert(NearbyServerPicker.PublicPlaceId(deep) == 606849621 && NearbyServerPicker.PublicPlaceId(site) == 606849621, "Pedido comum, por deep link e pelo site.");
        foreach (var chosen in new[]
                 {
                     null, "", "roblox://experiences/start?placeId=abc", deep + "&gameInstanceId=11111111-1111-1111-1111-111111111111", deep + "&linkCode=1", deep + "&isPlayTogetherGame=true", deep + "&joinAttemptOrigin=friendServerListJoin",
                     Site("request=RequestPrivateGame&placeId=1&accessCode=x"), Site("request=RequestGameJob&placeId=1&gameId=x"), Site("request=RequestFollowUser&userId=1"),
                     Site("request=RequestGame&placeId=1&isPlayTogetherGame=true"), Site("request=RequestGame&placeId=1&joinAttemptOrigin=friendServerListJoin"),
                 })
        {
            Assert(NearbyServerPicker.PublicPlaceId(chosen) is null, $"Destino já escolhido ou link inválido não muda: {chosen}");
        }

        static string Id(int n) => $"{n:D8}-0000-0000-0000-000000000000";
        static string Live(int n, int playing, int ping) => $$"""{"id":"{{Id(n)}}","maxPlayers":10,"playing":{{playing}},"fps":60.0,"ping":{{ping}}}""";
        static string Where(int n, string country) => $$"""{"server_id":"{{Id(n)}}","country":"{{country}}"}""";
        var servers = $$"""{"data":[{{Live(1, 5, 5)}},{{Live(2, 5, 30)}},{{Live(3, 5, 20)}},{{Live(4, 9, 8)}},{{Live(5, 1, 9)}},{"id":"a b","maxPlayers":10,"playing":5,"ping":1},{"id":"{{Id(6)}}","maxPlayers":10}]}""";
        var places = $$"""{"servers":[{{Where(1, "United States")}},{{Where(2, "Brazil")}},{{Where(3, "Brazil")}},{{Where(4, "Brazil")}},{{Where(5, "Brazil")}}]}""";
        var asked = new List<string>();
        using var npHttp = new HttpClient(new FakeHttpHandler(r =>
        {
            lock (asked) { asked.Add(r.RequestUri!.ToString()); }
            return FakeHttpHandler.Text(r.RequestUri!.Host == "games.roblox.com" ? servers : places);
        }));
        Assert(await NearbyServerPicker.PickAsync(deep, "Brazil", http: npHttp) == $"{deep}&gameInstanceId={Id(3)}", "Menor ping do país; ignora país errado, quase cheio e quase vazio.");
        Assert(await NearbyServerPicker.PickAsync(deep, "Brazil", Id(3), npHttp) == $"{deep}&gameInstanceId={Id(2)}", "Tentar outro não volta ao mesmo servidor.");
        Assert(await NearbyServerPicker.PickAsync(site, "Brazil", http: npHttp)
               == Site($"request=RequestGameJob&browserTrackerId=1&placeId=606849621&isPlayTogetherGame=false&joinAttemptOrigin=PlayButton&gameId={Id(3)}"), "Link do site vira pedido do servidor escolhido.");
        Assert(await NearbyServerPicker.PickAsync(Site("request=RequestGame&placeId=1&data=xrequest=RequestGame"), "Brazil", http: npHttp)
               == Site($"request=RequestGameJob&placeId=1&data=xrequest=RequestGame&gameId={Id(3)}"), "Só o parâmetro request muda.");
        Assert(await NearbyServerPicker.PickAsync(deep, "Chile", http: npHttp) == deep, "Sem servidor no país: link intacto.");
        Assert(!asked.Any(u => u.Contains("TICKET")), "O ticket de login nunca vai para as consultas.");
        foreach (var bad in new Func<HttpResponseMessage>[] { () => FakeHttpHandler.Status(429), () => FakeHttpHandler.Text("{}"), () => FakeHttpHandler.Text("<html>"), FakeHttpHandler.Stalled })
        {
            using var badHttp = new HttpClient(new FakeHttpHandler(_ => bad()));
            Assert(await NearbyServerPicker.PickAsync(deep, "Brazil", http: badHttp) == deep, "Falha na consulta não impede de jogar.");
        }

        // Lista para escolher: todos os servidores, com lugar quando conhecido; sem a RoValra a lista ainda vem
        var (listed, noNext) = await NearbyServerPicker.ListAsync(606849621, http: npHttp);
        Assert(listed.Count == 6 && noNext is null && listed[1].Country == "Brazil" && listed[5] is { Ping: null, Place: "Lugar desconhecido" }, "Lista completa, com e sem lugar.");
        using var noPlaces = new HttpClient(new FakeHttpHandler(r => r.RequestUri!.Host == "games.roblox.com"
            ? FakeHttpHandler.Text(servers.Replace("{\"data\"", "{\"nextPageCursor\":\"a+b\",\"data\"")) : FakeHttpHandler.Status(500)));
        var (blind, next) = await NearbyServerPicker.ListAsync(606849621, http: noPlaces);
        Assert(blind.Count == 6 && next == "a+b" && blind.All(s => s.Country.Length == 0), "Sem a RoValra: servidores sem lugar, com próxima página.");
        Assert(new GameServer("", 0, 0, null, "Osasco", "Brazil", "BR").Place.StartsWith("Osasco, Bra") && new GameServer("", 0, 0, null, "X", "Brazil", "??").Place == "X, Brazil", "Lugar com país; código inválido usa o nome em inglês.");
        foreach (var (text, id) in new (string, long?)[]
                 {
                     (" 606849621 ", 606849621), ("https://www.roblox.com/games/606849621/Jailbreak", 606849621), ("https://www.roblox.com/pt/games/606849621", 606849621),
                     (deep, 606849621), ("", null), ("Jailbreak", null), ("0", null), ("99999999999999999999", null),
                 })
        {
            Assert(NearbyServerPicker.PlaceIdFromText(text) == id, $"Número do jogo em '{text}'.");
        }

        // Aviso no canto: uma vez por servidor e só para quem acabou de entrar
        var joinAt = DateTimeOffset.UtcNow;
        var joined = new ServerSessionInfo("606849621", "job-1", "1.2.3.4", "x.log", joinAt);
        Assert(ServerNotice.IsNewJoin(joined, null, joinAt.AddSeconds(2)) && ServerNotice.IsNewJoin(joined, joined with { JobId = "job-0" }, joinAt.AddSeconds(2))
               && ServerNotice.IsNewJoin(joined, joined with { DetectedAtUtc = joinAt.AddMinutes(-3) }, joinAt.AddSeconds(2)), "Entrada nova avisa, inclusive em teleporte e ao voltar ao mesmo servidor.");
        Assert(!ServerNotice.IsNewJoin(joined, joined, joinAt.AddSeconds(3)) && !ServerNotice.IsNewJoin(joined, null, joinAt.AddMinutes(5)) && !ServerNotice.IsNewJoin(null, null, joinAt), "Entrada já avisada, partida antiga ou fora de jogo: não avisa.");
    }

    // 17. Metadados de versão dos executáveis (estúdio dead pilot e versão de cada edição)
    foreach (var (asm, expectedVersion, studio) in new[]
             {
                 (typeof(LeaguesHardcodedPolicy).Assembly, "1.3.1", "dead pilot"),
                 (typeof(SafeZipExtractor).Assembly, "1.3.1", "dead pilot"),
                 (typeof(FreeStyleEditionPolicy).Assembly, "1.12.0", "dead pilot")
             })
    {
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
        Assert(info.CompanyName == studio, $"CompanyName de {asm.GetName().Name} deve ser {studio} (obtido '{info.CompanyName}').");
        Assert(info.LegalCopyright?.Contains(studio) == true, $"Copyright de {asm.GetName().Name} deve citar {studio}.");
        Assert(info.FileVersion?.StartsWith(expectedVersion) == true, $"FileVersion de {asm.GetName().Name} deve ser {expectedVersion} (obtido '{info.FileVersion}').");
    }

    Console.WriteLine("TODOS OS TESTES DO PILOTSTRAP PASSARAM COM SUCESSO.");
}
finally
{
    if (Directory.Exists(tempBase))
    {
        Directory.Delete(tempBase, recursive: true);
    }
}

/// <summary>Servidor HTTP falso para os testes de download (sem rede de verdade).</summary>
sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(_respond(request));

    public static HttpResponseMessage Status(int code) => new((System.Net.HttpStatusCode)code);

    public static HttpResponseMessage Text(string text) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(text) };

    public static HttpResponseMessage Bytes(byte[] bytes) => new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    /// <summary>Resposta que manda alguns bytes e depois trava para sempre.</summary>
    public static HttpResponseMessage Stalled() => new(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new StallingStream()) };

    private sealed class StallingStream : Stream
    {
        private bool _sentFirst;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentFirst)
            {
                _sentFirst = true;
                buffer.Span[0] = 0x50;
                return 1;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}

/// <summary>IProgress síncrono (Progress&lt;T&gt; posta no contexto e chegaria fora de ordem no teste).</summary>
sealed class ListProgress<T> : IProgress<T>
{
    private readonly object _lock = new();
    public List<T> Items { get; } = new();
    public void Report(T value) { lock (_lock) { Items.Add(value); } }
}
