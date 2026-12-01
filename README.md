<p align="center">
  <img src="assets/logo.png" alt="PilotStrap Official Logo" width="220" style="border-radius:16px;" />
</p>

# PilotStrap — Mango Inc / Pilot Store
- NAO eu nao me sinto feliz de usar ia na foto
Bootstrapper open-source de Roblox em C# (.NET 8 / WPF), projetado com dois executáveis independentes, isolamento total de diretórios e foco em transparência para auditoria de ligas competitivas (como **Azure Latch**).

## Tabela Rápida de Auditoria (PC Check — Leagues vs FreeStyle)

| Critério de Verificação | `PilotStrap-Leagues.exe` (Competitivo) | `PilotStrap-FreeStyle.exe` (Casual / Treino) |
| :--- | :--- | :--- |
| **Nome do Processo (`.exe`)** | `PilotStrap-Leagues.exe` | `PilotStrap-FreeStyle.exe` |
| **Título da Janela** | `PilotStrap — LEAGUES EDITION` | `PilotStrap — FREESTYLE EDITION` |
| **Paleta & Identificação Visual** | **Azul / Verde** (`leagues.ico`) + Selo `LEAGUES EDITION — PC CHECK COMPLIANT (240 FPS CAP)` | **Roxo / Vermelho** (`freestyle.ico`) + Marca d'Água fixa `FREESTYLE EDITION — NOT FOR ANY SERIUS GAME TYPE` |
| **Diretório Isolado (`%localappdata%`)** | `%localappdata%\PilotStrapLeagues` | `%localappdata%\PilotStrapFreeStyle` |
| **Trava de FPS (`DFIntTaskSchedulerTargetFps`)** | Hard-coded `<= 240` (`<= 0` ou `> 240` forçados para `240`) | Desbloqueado (`300+ FPS` para monitores 300Hz+) |
| **Trava de Framebuffer (`DFIntMaxFrameBufferSize`)** | Hard-coded `10` (imutável) | Padrão / Livre |
| **MTU & Blacklist Física/Rede** | `DFIntConnectionMTUSize = 1492` + 11 categorias bloqueadas | Uso livre casual/treino (sem cheats/injeção) |
| **Status no Discord Rich Presence** | `Jogando via PilotStrap (LEAGUE)` (`Leagues Edition \| 240 FPS Cap`) | `Jogando via PilotStrap (FREESTYLE)` (`FREESTYLE EDITION - NOT FOR ANY SERIUS GAME TYPE`) |
| **Relatório SHA-256 (`AuditReport.json`)** | `%localappdata%\PilotStrapLeagues\Logs\AuditReport.json` (`.\PilotStrap-Leagues.exe --audit`) | `%localappdata%\PilotStrapFreeStyle\Logs\AuditReport.json` |
| **ReShade / DLL proxy** | **Bloqueado**: zero código de ReShade no binário; qualquer `dxgi.dll`, `d3d*.dll`, `ReShade.ini` ou `reshade-shaders` em `Versions\*` é removido, registrado em `RemovedForeignModules` e o launch é recusado se não puder ser removido | Opcional: ReShade oficial (reshade.me) instalado como `dxgi.dll` só em `%localappdata%\PilotStrapFreeStyle\Versions\<versão>` |

## 1. Arquitetura e Isolamento de Diretórios

A solution `PilotStrap.sln` contém dois executáveis distintos compartilhando apenas a biblioteca base `PilotStrap.Core`. Cada edição mantém sua própria árvore de `Versions\`, `ClientSettings\ClientAppSettings.json`, `Downloads\`, `Config\launcher.json`, `Modifications\` e `Logs\AuditReport.json`, garantindo que nunca compartilhem configurações ou arquivos JSON.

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
- **FreeStyle**: além disso, permite opcionalmente o ReShade (ver abaixo), que é um arquivo `dxgi.dll` carregado pelo próprio cliente a partir da sua pasta — nada é injetado em processo, e desativar apaga o arquivo.
- Pacotes do Roblox: download com verificação MD5, gravação via `.part` + move atômico, extração com `SafeZipExtractor` (bloqueia ZipSlip, `:`/ADS, nomes inválidos e zip bombs) e launch recusado se a versão não estiver completa.

## 3.1 ReShade (somente `PilotStrap-FreeStyle.exe`)

- Página **ReShade & Shaders**: baixar/atualizar, ativar/desativar, escolher preset, importar `.ini`, criar preset a partir dos shaders instalados e remover.
- Download do instalador oficial em `reshade.me` (versão sem add-ons; a DLL é extraída do zip anexado ao instalador) e dos shaders padrão de `github.com/crosire/reshade-shaders` (branch `slim`).
- Tudo fica em `%localappdata%\PilotStrapFreeStyle\ReShade`; a instalação na versão é só `dxgi.dll` + `ReShade.ini` (com caminhos absolutos para shaders e preset). No jogo, **Home** abre o menu do ReShade.
- O código do ReShade existe apenas no projeto `PilotStrap.FreeStyle`; os testes garantem que o assembly da Leagues não contém nenhum tipo de ReShade nem referencia o FreeStyle.
- O suporte do Roblox ao ReShade pode mudar a qualquer momento; se o cliente recusar a DLL, basta desativar na página.

## 4. Webpage de FastFlags (`/web`)

A pasta `/web` (`index.html`, `styles.css`, `app.js`) contém um catálogo responsivo em HTML/CSS/JS puro com:
- FastFlags legais da allowlist divididas em **Performance/FPS**, **Gráficos/Cinema**, **Rede/Estabilidade** e **Interface**.
- Selos de compatibilidade (**Permitido: Leagues** vs **Exclusivo: FreeStyle**).
- Gerador e copiador de `ClientAppSettings.json` com 1 clique + validador PC Check integrado.

## 5. Build e Testes

```powershell
dotnet build PilotStrap.sln -c Release
dotnet test PilotStrap.sln -c Release --no-build
```
