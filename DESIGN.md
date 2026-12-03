# PilotStrap — design

Mundo: **painel de voo**. Instrumento, não vitrine. Fundo grafite sólido, linhas finas, leituras em fonte mono.

## Tokens (src/PilotStrap.Core/UI/*Theme.xaml)

| Papel | Valor |
|---|---|
| Fundo da janela | `#0E1013` sólido (sem degradê) |
| Barras (título, abas, rodapé) | `#0A0C0F` |
| Superfície / hover | `#15181C` / `#1C2025` |
| Linha fina | `#262A30` |
| Texto / secundário / sutil | `#E8EAED` / `#A9AFB7` / `#858C95` |
| Leagues — acento / sobre acento | `#3DDC84` / `#06210F` |
| FreeStyle — acento / sobre acento | `#B866F7` / `#1A0629` |

- Cantos: 4 px em controles, 6 px em grupos. Sem sombra, sem vidro, sem brilho.
- Tipo: Segoe UI Variable; números, versões, hashes e contagens em Cascadia Mono (dado, não enfeite).
- Ícones: Segoe Fluent Icons, um traço só.

## Assinaturas

- **Faixa da edição**: barra vertical sólida na borda esquerda do launcher com o código `LG` ou `FS`.
- **Checklist pré-voo**: o launcher lista Cliente, FastFlags, Integridade/ReShade, FPS e o que acontece depois de abrir.
- **Abas no topo** nas configurações, sublinhadas na cor da edição.
