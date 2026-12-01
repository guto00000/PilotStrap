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

## 1. Arquitetura e Isolamento de Diretórios

A solution `PilotStrap.sln` contém dois executáveis distintos compartilhando apenas a biblioteca base `PilotStrap.Core`. Cada edição mantém sua própria árvore de `Versions\`, `ClientSettings\ClientAppSettings.json`, `Downloads\`, `Config\launcher.json`, `Modifications\` e `Logs\AuditReport.json`, garantindo que nunca compartilhem configurações ou arquivos JSON.

## 2. Travas Hard-Coded e Blacklist (`PilotStrap-Leagues.exe`)

Na inicialização (`OnStartup`), ao alterar presets e imediatamente antes de iniciar `RobloxPlayerBeta.exe`, `LeaguesHardcodedPolicy` sanitiza o `ClientAppSettings.json` de staging e de todas as pastas `Versions\*\ClientSettings\`:

- **Teto de FPS**: `DFIntTaskSchedulerTargetFps <= 240` (valores `<= 0` ou `> 240` são sobrescritos para `240`).
- **Frame Buffer**: `DFIntMaxFrameBufferSize` travado em `10`.
- **MTU de Rede**: `DFIntConnectionMTUSize` travado em `1492` (qualquer outra chave contendo `MTUSize` ou valor diferente de `1492` é corrigido/removido).
- **Blacklist Ativa (substring case-insensitive)**: `Humanoid`, `Worldstep`, `Timestep`, `Substep`, `DataSender`, `Replicator`, `Collision`, `Hipheight`, `Velocity`, `Altitude`, `Freefall`.

Para auditoria rápida em PC Check via CLI:
```powershell
.\PilotStrap-Leagues.exe --audit
```
O comando gera `%localappdata%\PilotStrapLeagues\Logs\AuditReport.json` com o SHA-256 do binário e do `ClientAppSettings.json` ativo.

## 3. Segurança e Integridade

- Zero manipulação de memória de processo, zero injeção de DLL, zero hooks em `RobloxPlayerBeta.exe` e zero bypass de Hyperion.
- Toda configuração ocorre exclusivamente via `ClientSettings\ClientAppSettings.json` e `GlobalBasicSettings_13.xml` suportados pelo cliente oficial.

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
