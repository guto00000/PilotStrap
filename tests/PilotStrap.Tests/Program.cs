using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Deployment;
using PilotStrap.Core.Models;
using PilotStrap.Core.Telemetry;
using PilotStrap.FreeStyle.Policy;
using PilotStrap.Leagues.Security;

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
    Assert(leagueGameJson.Contains("roblox://experiences/start?placeId=123456789\\u0026gameInstanceId=11111111-2222-3333-4444-555555555555")
        || leagueGameJson.Contains("roblox://experiences/start?placeId=123456789&gameInstanceId=11111111-2222-3333-4444-555555555555"),
        "Discord RPC deve incluir deep link do servidor.");
    Assert(leagueGameJson.Contains("https://www.roblox.com/games/123456789"), "Discord RPC deve incluir botão Página do Jogo.");

    var freeGameJson = DiscordRichPresencePipe.BuildGameActivityJson(EditionKind.FreeStyle, mockSession, 4321);
    Assert(freeGameJson.Contains("Jogando via PilotStrap (FREESTYLE)"), "Discord RPC FreeStyle deve exibir a edição no State.");

    Console.WriteLine("TODOS OS TESTES DO PILOTSTRAP PASSARAM COM SUCESSO.");
}
finally
{
    if (Directory.Exists(tempBase))
    {
        Directory.Delete(tempBase, recursive: true);
    }
}
