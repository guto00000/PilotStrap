# PilotStrap — produto

Bootstrapper de Roblox para Windows (WPF, .NET 8), feito por dead pilot. Duas edições, dois exe:

- **Leagues** — modo competitivo. FastFlags travadas no código, checagem de integridade antes de abrir, sem mods. Precisa passar em PC check de liga.
- **FreeStyle** — modo livre. FPS desbloqueado, ReShade por overlay, RTX/DLDSR, editor de FastFlags (preso à allowlist). Não é para jogo sério.

## Quem usa e onde

Jogador de Roblox no PC, geralmente à noite, com o jogo já em mente: abre o app para clicar em Jogar. Configurações são visitadas raramente. Língua: português do Brasil.

## Superfícies

- **Launcher** (modo Operate): uma janela pequena, Jogar em um clique, estado das checagens visível.
- **Configurações** (modo Operate): quatro abas — Geral, FFlags, Visual e mods, Otimização.

## Princípios

- O app some quando o Roblox abre (só fica se o Discord, DLDSR ou programas abertos junto precisarem).
- A edição tem que ser reconhecível de longe: Leagues verde, FreeStyle violeta.
- Nada de parecer Bloxstrap/Fishstrap: sem barra lateral de ícones.
- Visual de vidro do site da dead pilot (modo night), decidido pelo dono do estúdio em 2026-12-13.
- FreeStyle é pensado junto com o Spotify: player no launcher, no rodapé e na bandeja durante o jogo.
- Código 100% próprio, sem bibliotecas de UI de terceiros.
