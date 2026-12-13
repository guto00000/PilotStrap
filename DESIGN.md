# PilotStrap — design

Mundo: **painel de voo de vidro** (modo night de team.dead-pilot.org). Instrumento, não vitrine. Janela transparente com desfoque do Windows, vidro escuro, fio de luz em cima, leituras em fonte mono.

## Tokens (src/PilotStrap.Core/UI/*Theme.xaml)

| Papel | Valor |
|---|---|
| Fundo da janela | desfoque do Windows + véu `#050505` (launcher 22%, configurações 33%); sólido no Windows 10 |
| Barras (título, abas, rodapé) | vidro `#6B121212` |
| Card / hover | vidro `#6B171717`→`#800C0C0C` / `#80222222`→`#94141414` |
| Borda | branco 32% em cima → 14% → 10% (fio de luz) |
| Texto / secundário / sutil | `#F5F5F5` / `#A3A3A3` / `#8A8A8A` |
| Spotify (só no que é do Spotify) | `#1ED760`, texto preto em cima |
| Leagues — acento / sobre acento | `#3DDC84` / `#06210F` |
| FreeStyle — acento / sobre acento | `#B866F7` / `#1A0629` |

- Cantos: 8 px em controles, 12 px em cards. Sem sombra colorida, sem brilho.
- Tipo: Segoe UI Variable; números, versões, hashes e contagens em Cascadia Mono (dado, não enfeite).
- Ícones: Segoe Fluent Icons, um traço só.

## Assinaturas

- **Faixa da edição**: barra vertical sólida na borda esquerda do launcher com o código `LG` ou `FS`.
- **Checklist pré-voo**: o launcher lista Cliente, FastFlags, Integridade/ReShade, FPS e o que acontece depois de abrir.
- **Abas no topo** nas configurações, sublinhadas na cor da edição.
- **Player do Spotify** (FreeStyle): capa, faixa, tempo, barra verde e botão tocar verde redondo; no launcher, no rodapé e no menu da bandeja.
