<p align="center">
  <img src="assets/logo.png" alt="PilotStrap Official Logo" width="220" style="border-radius:16px;" />
</p>

# PilotStrap — dead pilot
Um projeto do estúdio **dead pilot** · [dead-pilot.org](https://dead-pilot.org) *(o site ainda está em construção)*

Bootstrapper open-source de Roblox em C# (.NET 8 / WPF), projetado com dois executáveis independentes, isolamento total de diretórios e foco em transparência para auditoria de ligas competitivas (como **Azure Latch**).

<p align="center">
  <a href="https://github.com/guto00000/PilotStrap/releases/latest"><b>⬇ FreeStyle (Roblox normal)</b></a> ·
  <a href="https://github.com/guto00000/PilotStrap/releases/tag/v1.3.1"><b>⬇ Leagues (ligas / PC Check)</b></a> ·
  <a href="#league--pc-check-staff-notice">League &amp; PC Check staff</a> ·
  <a href="#code-signing-policy">Code signing policy</a> ·
  <a href="#privacy-policy--política-de-privacidade">Privacy policy</a> ·
  <a href="LICENSE">Licença MIT</a>
</p>

> **About (English):** PilotStrap is an open-source (MIT) Roblox bootstrapper for Windows written in C# / .NET 8 / WPF. It downloads the official Roblox client from Roblox's own CDN (MD5-verified), applies graphics presets and FastFlags through the officially supported `ClientAppSettings.json`, shows the current game on Discord Rich Presence and keeps a local "continue playing" list. It ships as two separate executables: **Leagues** (hard-coded 240 FPS cap and other locks, auditable for competitive "PC checks", blocks any ReShade/proxy DLL) and **FreeStyle** (unlocked FPS for casual play, optional official ReShade). It does **not** read or write game memory, inject code into the Roblox process, hook it, or bypass Roblox's anti-cheat (Hyperion). PilotStrap is made by the **dead pilot** studio ([dead-pilot.org](https://dead-pilot.org)) and is not affiliated with Roblox Corporation or Discord.

## Download e verificação

1. Baixe a edição que você quer. São executáveis únicos (`win-x64`, self-contained): não precisam de instalação nem do .NET instalado.
   - **FreeStyle** (Roblox normal / treino): [última release](https://github.com/guto00000/PilotStrap/releases/latest) → `PilotStrap-FreeStyle.exe` (v1.12.0).
   - **Leagues** (ligas / PC Check): [release v1.3.1](https://github.com/guto00000/PilotStrap/releases/tag/v1.3.1) → `PilotStrap-Leagues.exe`. A Leagues só recebe mudanças de visual e estabilidade; as travas de PC Check (240 FPS etc.) não mudam.
2. Confira o SHA-256 com o [`SHA256SUMS.txt`](SHA256SUMS.txt) da release:
   ```powershell
   Get-FileHash .\PilotStrap-Leagues.exe -Algorithm SHA256
   ```
3. Abra o `.exe`. Na primeira vez ele baixa o cliente oficial do Roblox para a pasta isolada da edição.

Requisitos: Windows 10/11 x64.

## O que ele faz

- **Janela inicial compacta**: *Iniciar o Roblox*, *Configurações*, *Meus jogos* e *GitHub*. Links "Jogar" do site (`roblox-player:`) e deep links `roblox://` abrem nela e iniciam o jogo; ela fecha sozinha quando o Roblox fecha.
- **Janela de configurações** com menu lateral (Principal / Configuração): presets gráficos, limite de FPS, FastFlags (prévia do JSON), Discord e auditoria.
- **Continuar jogando**: cards com thumbnail, criador e data de entrada dos últimos jogos, com botão **Jogar**. A lista é montada localmente a partir das partidas e dos logs do próprio Roblox (`%localappdata%\Roblox\logs`).
- **Modo 0ms** (FreeStyle): ao abrir um jogo, procura um servidor público no seu país e entra nele (servidores vivos pela API do Roblox, país pela RoValra; sem cookie nem conta). Se não achar, o Roblox escolhe. Durante a partida, avisa se você caiu longe, com opção de tentar outro, e se algum programa está pesando na CPU. Não mexe na rede nem fecha programas.
- **Escolher servidor** (FreeStyle): lista os servidores públicos de um jogo por país, com jogadores e ping médio, e entra no que você clicar.
- **Mostrar o servidor ao entrar** (FreeStyle): aviso no canto do Roblox com o jogo e a cidade do servidor; some sozinho.
- **Favoritos e tempo jogado** (FreeStyle): a estrela fixa um jogo no começo da lista, e o tempo de cada jogo continua salvo mesmo quando ele sai dela.
- **Atalho de jogo** (FreeStyle): botão no card que cria na área de trabalho um atalho que já abre aquele jogo.
- **Backup e diagnóstico** (FreeStyle): exporta e restaura as configurações num arquivo, e copia um relatório de erro sem o seu nome de usuário. Nada é enviado.
- **Desfazer por opção** (FreeStyle): uma seta aparece ao lado do que está diferente do padrão e volta só aquela opção.
- **Programas por jogo** (FreeStyle): cada programa de "Abrir junto" pode abrir só num jogo. Vale ao entrar por card, atalho ou link, não ao trocar de jogo dentro do Roblox.
- **Etapas da abertura e erros com solução**: a janela mostra cada etapa com o tempo. No FreeStyle, os erros de internet, antivírus e disco dizem o que fazer.
- **Flags de outro launcher** (FreeStyle): traz as do Bloxstrap, Corestrap, Fishstrap, Froststrap ou Voidstrap. Só entram as que o Roblox aceita.
- **Roblox novo baixado antes de jogar** (FreeStyle): quando sai versão nova, os pacotes são baixados com o app aberto ou logo depois que o jogo fecha. Para se um jogo abrir, não usa internet limitada e dá para desligar.
- **Perfil de flags por jogo** (FreeStyle): ao entrar por card, atalho ou link, o jogo escolhido abre com o perfil dele; os outros seguem com as suas flags de sempre.
- **Tempo jogado na semana** (FreeStyle): total, últimos 7 dias e botão para apagar.
- **Discord Rich Presence** (app oficial *Pilot strap*): jogo atual, criador e ícone, o strap/edição em uso, cronômetro desde a entrada e botões *Entrar no Servidor* / *Página do Jogo*. Pode ser desligado. Application ID personalizado é opcional.
- **Download do cliente** direto da CDN oficial do Roblox, com verificação MD5, gravação atômica (`.part`) e extração segura (`SafeZipExtractor`); o launch é recusado se a versão não estiver completa.
- **ReShade por overlay** (somente FreeStyle, opcional): efeitos do ReShade sobre o Roblox **sem injetar nada no jogo** (ver 3.1).
- **Visuais do FreeStyle** (Performance, Equilibrado, Cinema e **Cinema ++**) feitos só com as FastFlags que o Roblox ainda aceita localmente (lista oficial `DFStringAllowedPublicFlags`); flags fora da lista são descartadas e aparecem no relatório.
- **RTX da NVIDIA** (somente FreeStyle): o Cinema ++ usa **DLDSR** (o Windows vai para uma resolução maior só enquanto o Roblox está aberto e volta sozinho depois) e a página tem atalhos para RTX Dynamic Vibrance e RTX HDR no NVIDIA App. Nada é injetado no Roblox. DLSS não é possível: o Roblox não implementa DLSS no motor.

## Tabela Rápida de Auditoria (PC Check — Leagues vs FreeStyle)

| Critério de Verificação | `PilotStrap-Leagues.exe` (Competitivo) | `PilotStrap-FreeStyle.exe` (Casual / Treino) |
| :--- | :--- | :--- |
| **Nome do Processo (`.exe`)** | `PilotStrap-Leagues.exe` | `PilotStrap-FreeStyle.exe` |
| **Título da Janela** | `PilotStrap — LEAGUES EDITION` | `PilotStrap — FREESTYLE EDITION` |
| **Paleta & Identificação Visual** | **Azul / Verde** (`leagues.ico`) + Selo `LEAGUES EDITION — PC CHECK COMPLIANT (240 FPS CAP)` | **Roxo / Vermelho** (`freestyle.ico`) + Marca d'Água fixa `FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE` |
| **Diretório Isolado (`%localappdata%`)** | `%localappdata%\PilotStrapLeagues` | `%localappdata%\PilotStrapFreeStyle` |
| **Trava de FPS (`DFIntTaskSchedulerTargetFps`)** | Hard-coded `<= 240` (`<= 0` ou `> 240` forçados para `240`) | Desbloqueado: **Automático** (taxa do monitor, padrão), fixo de 60 a 540 ou sem limite; o mesmo valor vai para o FastFlag e para o limite do menu do Roblox |
| **Trava de Framebuffer (`DFIntMaxFrameBufferSize`)** | Hard-coded `10` (imutável) | Padrão / Livre |
| **MTU & Blacklist Física/Rede** | `DFIntConnectionMTUSize = 1492` + 11 categorias bloqueadas | Uso livre casual/treino (sem cheats/injeção) |
| **Status no Discord Rich Presence** | Jogo atual + `Jogando via PilotStrap (LEAGUE)` | Jogo atual + `Jogando via PilotStrap (FREESTYLE)` |
| **Relatório SHA-256 (`AuditReport.json`)** | `%localappdata%\PilotStrapLeagues\Logs\AuditReport.json` (`.\PilotStrap-Leagues.exe --audit`) | `%localappdata%\PilotStrapFreeStyle\Logs\AuditReport.json` |
| **ReShade / DLL proxy** | **Bloqueado**: zero código de ReShade no binário; qualquer `dxgi.dll`, `d3d*.dll`, `ReShade.ini` ou `reshade-shaders` em `Versions\*` é removido, registrado em `RemovedForeignModules` e o launch é recusado se não puder ser removido | Opcional: ReShade oficial (reshade.me) rodando num **overlay separado**, que captura a janela do jogo; nada vai para a pasta do Roblox |

### League & PC Check Staff Notice

> [!IMPORTANT]
> If any player in your Azure Latch (AZL) or competitive league is using PilotStrap Leagues and your organization introduces new FastFlag restrictions or compliance rules, contact me on Discord (@blue_nade) or via email (augusto@dead-pilot.org) so I can update the hard-coded policy and release a compliant build.

## 1. Arquitetura e Isolamento de Diretórios

A solution `PilotStrap.sln` contém dois executáveis distintos compartilhando apenas a biblioteca base `PilotStrap.Core`. Cada edição mantém sua própria árvore de `Versions\`, `ClientSettings\ClientAppSettings.json`, `Downloads\`, `Config\launcher.json`, `History\`, `Modifications\` e `Logs\AuditReport.json`, garantindo que nunca compartilhem configurações ou arquivos JSON.

| Projeto | Conteúdo |
| :--- | :--- |
| `src/PilotStrap.Core` | Download/extração do cliente, FastFlags, Discord RPC, monitor de partida, histórico, janela inicial e estilos compartilhados |
| `src/PilotStrap.Leagues` | Edição competitiva: `LeaguesHardcodedPolicy` + `LeaguesClientIntegrityGuard` |
| `src/PilotStrap.FreeStyle` | Edição casual: política livre + `ReShadeManager` |
| `tests/PilotStrap.Tests` | Suíte de auditoria (travas, ZipSlip, Discord, ReShade, histórico, metadados) |
| `web/` | Catálogo de FastFlags em HTML/CSS/JS |

## 2. Travas Hard-Coded e Blacklist (`PilotStrap-Leagues.exe`)

Na inicialização (`OnStartup`), ao alterar presets e imediatamente antes de iniciar `RobloxPlayerBeta.exe`, `LeaguesHardcodedPolicy` sanitiza o `ClientAppSettings.json` de staging e de todas as pastas `Versions\*\ClientSettings\`:

- **Teto de FPS**: `DFIntTaskSchedulerTargetFps <= 240` (valores `<= 0` ou `> 240` são sobrescritos para `240`).
- **Frame Buffer**: `DFIntMaxFrameBufferSize` travado em `10`.
- **MTU de Rede**: `DFIntConnectionMTUSize` travado em `1492` (qualquer outra chave contendo `MTUSize` ou valor diferente de `1492` é corrigido/removido).
- **Blacklist Ativa (substring case-insensitive)**: `Humanoid`, `Worldstep`, `Timestep`, `Substep`, `DataSender`, `Replicator`, `Collision`, `Hipheight`, `Velocity`, `Altitude`, `Freefall`.
- **Zero ReShade / DLL proxy** (`LeaguesClientIntegrityGuard`): a cada sanitização e no pré-launch, `Versions\*` é varrido e `dxgi.dll`, `d3d9/10/11/12.dll`, `dinput8.dll`, `opengl32.dll`, `ReShade64/32.dll`, `ReShade.ini`, `ReShade.log`, `ReShadePreset.ini` e `reshade-shaders\` são apagados. Tudo que for removido entra em `RemovedForeignModules` no `AuditReport.json` (e reprova o `PassedAudit`); se algum arquivo estiver em uso, o launch é bloqueado.

Para auditoria rápida em PC Check via CLI:
```powershell
.\PilotStrap-Leagues.exe --audit
```
O comando gera `%localappdata%\PilotStrapLeagues\Logs\AuditReport.json` com o SHA-256 do binário e do `ClientAppSettings.json` ativo.

## 3. Segurança e Integridade

- Zero manipulação de memória de processo, zero injeção de DLL em processo, zero hooks em `RobloxPlayerBeta.exe` e zero bypass de Hyperion (nas duas edições).
- **Leagues**: toda configuração ocorre exclusivamente via `ClientSettings\ClientAppSettings.json` e `GlobalBasicSettings_13.xml` suportados pelo cliente oficial; nenhum arquivo extra é colocado na pasta do cliente.
- **FreeStyle**: além disso, permite opcionalmente o ReShade por **overlay** (ver abaixo): ele roda num processo do próprio PilotStrap que captura a janela do Roblox; nenhuma DLL vai para a pasta do jogo e nada é injetado no Roblox.
- Pacotes do Roblox: download com verificação MD5, gravação via `.part` + move atômico, extração com `SafeZipExtractor` (bloqueia ZipSlip, `:`/ADS, nomes inválidos e zip bombs) e launch recusado se a versão não estiver completa.

## 3.1 ReShade por overlay (somente `PilotStrap-FreeStyle.exe`)

O mesmo jeito do RiShade/[Unishade](https://github.com/OMouta/Unishade): o ReShade **não entra no Roblox**.

- O `PilotStrap-FreeStyle.exe` abre um segundo processo dele mesmo (`--reshade-overlay`). Esse processo carrega o ReShade **nele mesmo**, captura só a janela do Roblox com a captura de tela do Windows (`Windows.Graphics.Capture`, sem cursor e sem borda) e desenha o resultado numa janela por cima do jogo, transparente para cliques.
- **Otimizado para manter o FPS:** a imagem não passa pela CPU (cópia direto na GPU); só desenha quando o Roblox entrega frame novo; no máximo 1 frame na fila; para de trabalhar quando o Roblox não está em foco ou está minimizado; ReShade em modo de desempenho, com efeitos desligados nem carregados. O preset padrão (*Nítido*: CAS + Vibrance) custa quase nada.
- **Home** abre o menu do ReShade (o overlay passa a receber clique enquanto o menu está aberto); Home de novo fecha e devolve o foco ao Roblox.
- O overlay abre junto com o Roblox (ou na hora, se você ligar com o jogo aberto) e fecha quando o jogo fecha. Ele se recusa a rodar sobre um Roblox aberto pela edição Leagues.
- Página **ReShade & Shaders**: baixar/atualizar, ligar/desligar, escolher preset (*Nítido (leve)*, *Vivo*, *Cinema*, *Quente*), importar `.ini`, criar preset com os efeitos instalados e remover.
- Só é baixado quando você clica em **Baixar ReShade**: instalador oficial de `reshade.me` (versão sem add-ons; a DLL é extraída do zip anexado ao instalador) e três pacotes da lista oficial do ReShade: padrão (`crosire/reshade-shaders`), **SweetFX** e **prod80** (ambos MIT).
- Tudo fica em `%localappdata%\PilotStrapFreeStyle\ReShade`. Versões antigas do PilotStrap que usavam `dxgi.dll` na pasta do Roblox são limpas automaticamente.
- Limitações: Roblox em tela cheia (padrão, sem borda) ou em janela; efeitos que precisam da profundidade da cena (oclusão, RTGI) não funcionam, porque o overlay só vê a imagem; cerca de 1 frame a mais de atraso.
- O código do ReShade e do overlay existe apenas no projeto `PilotStrap.FreeStyle`; os testes garantem que o assembly da Leagues não contém nenhum tipo de ReShade nem referencia o FreeStyle.

## 4. Webpage de FastFlags (`/web`)

A pasta `/web` (`index.html`, `styles.css`, `app.js`) contém um catálogo responsivo em HTML/CSS/JS puro com:
- FastFlags legais da allowlist divididas em **Performance/FPS**, **Gráficos/Cinema**, **Rede/Estabilidade** e **Interface**.
- Selos de compatibilidade (**Permitido: Leagues** vs **Exclusivo: FreeStyle**).
- Gerador e copiador de `ClientAppSettings.json` com 1 clique + validador PC Check integrado.

## 5. Build e Testes

Requer o .NET SDK 8 ou superior.

```powershell
dotnet build PilotStrap.sln -c Release
dotnet test PilotStrap.sln -c Release --no-build
```

Executáveis de release (single-file, self-contained, `win-x64`):

```powershell
dotnet publish src\PilotStrap.Leagues\PilotStrap.Leagues.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish\leagues
dotnet publish src\PilotStrap.FreeStyle\PilotStrap.FreeStyle.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish\freestyle
```

### Builds automáticos (GitHub Actions)

O workflow [`.github/workflows/build.yml`](.github/workflows/build.yml) gera os binários oficiais de forma verificável, direto deste repositório:

- **Push / pull request na `main`**: restore, build, suíte de auditoria, publish das duas edições (single-file, self-contained, `win-x64`), conferência dos metadados de cada edição (estúdio e versão do próprio `.csproj`) e artefato `PilotStrap-<versão>-unsigned` com os dois `.exe` e o `SHA256SUMS.txt`.
- **Tag `v<versão>`** (precisa bater com o `<Version>` dos `.csproj`): faz o mesmo e cria uma release em **rascunho** com os `.exe`, para revisar e publicar à mão.
- **Assinatura**: o job *Assinatura (SignPath Foundation)* liga sozinho quando o repositório tiver a variável `SIGNPATH_ORGANIZATION_ID` e o segredo `SIGNPATH_API_TOKEN` (*Settings › Secrets and variables › Actions*). Os slugs podem ser ajustados com as variáveis `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG` e `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG`. Cada pedido de assinatura é aprovado manualmente na SignPath.

As duas edições continuam separadas de propósito, cada uma com nome de produto próprio nos metadados: **PilotStrap — Leagues Edition** para jogos profissionais/ligas de Roblox (PC Check) e **PilotStrap — FreeStyle Edition** para o Roblox normal.

Argumentos de linha de comando: `--settings` (abre direto as configurações), `--play` (inicia o Roblox), `--audit` (Leagues: gera o relatório e sai), `--sanitize-only` (aplica as configurações e sai).

## 6. Alterações no sistema

O PilotStrap só grava dentro das suas pastas isoladas, com estas exceções:

| O quê | Quando | Como desfazer |
| :--- | :--- | :--- |
| `HKCU\Software\Classes\roblox-player` e `HKCU\Software\Classes\roblox` (abrir links "Jogar" pelo PilotStrap) | **Só** ao clicar em *Registrar protocolos* na página Discord & Integrações | Reinstalar/abrir o Roblox oficial (ele registra os protocolos de volta) ou apagar essas chaves |
| `%localappdata%\Roblox\GlobalBasicSettings_13.xml` (limite de FPS do menu do Roblox, `FramerateCap`) | Ao iniciar o Roblox com a sincronização ligada (padrão; pode ser desligada em Gráficos). Leagues grava até 240; FreeStyle grava o mesmo valor do FastFlag (9999 = sem limite) para o FPS não oscilar | Mudar o limite de FPS no menu do Roblox ou desligar a opção |
| Overlay do ReShade (um segundo processo do FreeStyle, janela por cima do Roblox) | **Só** se você ativar o ReShade (FreeStyle), enquanto o Roblox estiver aberto | Desligar ou *Remover ReShade* na página do ReShade; ele também fecha sozinho com o Roblox |
| Qualidade gráfica do menu do Roblox (`SavedQualityLevel` / `GraphicsQualityLevel` no `GlobalBasicSettings_13.xml`) | **Só** com os visuais Cinema ou Cinema ++ do FreeStyle, ao iniciar o Roblox (vai para 10) | Mudar a qualidade no menu do Roblox ou escolher Performance/Equilibrado |
| Resolução do Windows (DLDSR) | **Só** com o Cinema ++ e a opção DLDSR ligada, enquanto o Roblox estiver aberto. A troca não é salva no Windows | Volta sozinha quando o Roblox fecha; se o PilotStrap fechar no meio, volta na próxima abertura (ou reinicie o PC) |
| Atalho na área de trabalho (`.lnk`) | **Só** ao clicar em *Criar atalho* no card de um jogo (FreeStyle) | Apagar o atalho |

## 7. Desinstalação

O PilotStrap não tem instalador. Para remover:

1. Feche o PilotStrap e o Roblox.
2. No FreeStyle, se usou ReShade: *ReShade & Shaders › Remover ReShade* (opcional, a pasta do passo 4 também leva tudo).
3. Apague os executáveis `PilotStrap-Leagues.exe` / `PilotStrap-FreeStyle.exe`.
4. Apague as pastas isoladas:
   ```powershell
   Remove-Item -Recurse -Force "$env:LOCALAPPDATA\PilotStrapLeagues", "$env:LOCALAPPDATA\PilotStrapFreeStyle"
   ```
5. Se registrou os protocolos, abra ou reinstale o Roblox oficial para ele voltar a abrir os links "Jogar".

## Privacy policy / Política de privacidade

PilotStrap has no telemetry, analytics, ads or accounts, and never reads or sends your Roblox or Discord credentials. It only contacts the services below, all needed for the features you use:

| Service | Purpose | Data sent |
| :--- | :--- | :--- |
| `clientsettings.roblox.com`, `setup.rbxcdn.com` (Roblox) | Find and download the official Roblox client | Standard HTTP requests (no personal data) |
| `apis.roblox.com`, `games.roblox.com`, `thumbnails.roblox.com` (Roblox) | Name, creator, icon and thumbnail of the game you are playing / recently played | Public place/universe IDs only |
| `ipinfo.io` | City of the game server, shown in the app and on Discord (FreeStyle can turn it off) | Only the game server's IP, never your account. Like any website, it also sees the IP you connect from |
| `apis.rovalra.com` (FreeStyle only) | Country of public servers, for *Modo 0ms* and *Escolher servidor* | Public place ID and server IDs. Like any website, it also sees the IP you connect from |
| `api.github.com` (FreeStyle only) | Check for a new PilotStrap version | Standard HTTP request |
| Discord desktop app (local IPC pipe) | Rich Presence (can be turned off) | Current game name, icon, edition and join/game-page links are handed to your local Discord app, which publishes them on your Discord profile under Discord's own [privacy policy](https://discord.com/privacy) |
| `reshade.me`, `github.com` (FreeStyle only) | Download ReShade and its official effect packages (standard, SweetFX, prod80) | Only when you click *Baixar ReShade*; standard HTTP requests |

Your settings, the "continue playing" list and the audit report are stored only on your PC in `%localappdata%\PilotStrapLeagues` / `%localappdata%\PilotStrapFreeStyle`. Roblox itself is subject to the [Roblox privacy policy](https://www.roblox.com/info/privacy).

**Português:** o PilotStrap não tem telemetria, anúncios nem contas e não lê nem envia suas credenciais do Roblox ou do Discord. Ele só acessa os serviços da tabela acima, para baixar o cliente oficial, mostrar os dados públicos do jogo e a cidade do servidor, procurar servidores perto, avisar de versão nova, atualizar o Discord (pode ser desligado) e, no FreeStyle, baixar o ReShade quando você pedir. Tudo o mais fica salvo só no seu PC.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **Committers and reviewers:** [guto00000](https://github.com/guto00000) (maintainer)
- **Approvers:** [guto00000](https://github.com/guto00000) (repository owner)

Only artifacts built from the source code in this repository are signed, and every signed release is manually approved. Changes proposed by anyone who is not a committer (e.g. pull requests) are reviewed by a team member before being merged. Third-party components that are downloaded at runtime (the Roblox client, ReShade) are not signed by this project.

## Licença e avisos

- Código sob a [licença MIT](LICENSE) © 2026 dead pilot ([dead-pilot.org](https://dead-pilot.org)).
- Interface Fluent com [WPF-UI](https://github.com/lepoco/wpfui) © Leszek Pomianowski e colaboradores, licença MIT (a mesma base de controles usada por outros bootstrappers como o Voidstrap; nenhum código do Voidstrap é incluído).
- Overlay com [Vortice](https://github.com/amerkoleci/Vortice.Windows) © Amer Koleci (MIT); a ideia do overlay sem injeção vem do [Unishade](https://github.com/OMouta/Unishade) © OMouta (MIT) — nenhum código dele é incluído.
- ReShade © crosire, [BSD 3-Clause](https://github.com/crosire/reshade/blob/main/LICENSE.md) — baixado sob demanda, não incluído nos binários. Efeitos SweetFX © CeeJay.dk e prod80 © prod80 (MIT), também baixados sob demanda.
- PilotStrap não é afiliado, endossado nem patrocinado pela Roblox Corporation ou pela Discord Inc. "Roblox" e "Discord" são marcas de seus respectivos donos.

---

> *"C é uma língua do mal. C# e outros derivados são o inferno, por isso o uso do Claude."* — **dead pilot** ([dead-pilot.org](https://dead-pilot.org))
