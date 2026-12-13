# Verificar pendrive

Botão **Verificar pendrive…** na tela Jogos (ao lado de "Limpar sobras…"). Lê a unidade escolhida na barra de unidade
— pendrive/HD externo ou a "pasta como unidade (teste)" — e lista o que está fora do padrão do OPL, do mais grave para
o mais leve: **Problema** (o jogo não abre ou não aparece), **Aviso** (pode dar errado), **Dica** (conselho).

Código: `src/PS2Kit.Core/Check/` (`DriveChecker` só lê; `DriveCheckFixer` aplica uma correção) e, na interface,
`DriveCheckViewModel`, `DriveCheckDialog` e `GamesViewModel.Check.cs`.
Origem: proposta 2 ("Exame do pendrive") de `docs/analise-opl-manager.md`. Não refaz o que o Painel de jogos já tem:
apaga nada e aponta para "Limpar sobras…", "Apagar sobras…", "Completar artes" e o filtro "Mostrar:"; os nomes
propostos usam a mesma regra de "Corrigir nomes" (`GameFileName.ForIso`).

## Regras usadas

- **Pastas esperadas:** `DVD CD ART CFG VMC CHT THM APPS`. Nomes parecidos conhecidos (`ISO`, `JOGOS`, `GAMES`, `CAPAS`,
  `COVERS`, `CHEATS`, `TEMAS`, `CONFIG`, `APP`…) viram sugestão de renomear, se a pasta certa ainda não existir.
  `DVD`/`CD` dentro de uma subpasta (`PS2\DVD`) é **Problema**: o OPL só olha a raiz.
- **CD ou DVD pelo tamanho:** até 700 MiB é CD, a mesma regra de `DiscInspector` (para `.zso`, o tamanho do disco
  descompactado).
- **Nome:** fora do exFAT, o OPL antes da 1.2 só lista `CÓDIGO.Nome.iso`; o nome tem até 64 bytes (OPL 0.9 a 1.1,
  `GameFileName.IsoTitleMaxBytes`). O nome proposto vem de `GameFileName.ForIso`, o mesmo do resto do kit. O código
  do nome é comparado com o `BOOT2` do `SYSTEM.CNF` (leitura ISO9660, nunca UDF).
- **ISO com nome simples também em exFAT (0.10.1):** nas betas recentes do OPL (ex.: 1.2.0 beta 2271) um `.iso` sem
  o prefixo `CÓDIGO.` não aparece na lista (issues #1749, #1805 e #1812 do Open-PS2-Loader; o isofs não implementa
  `lseek64` depois de uma mudança no ps2sdk; correção no PR #1808, sem merge em 10/12/2026). Por isso todo `.iso`
  sem código no nome vira aviso, e o nome proposto é sempre `CÓDIGO.Nome.iso`. Sem leitura do `SYSTEM.CNF` ou com o
  destino já existente, não há botão Corrigir. `.zso` em exFAT continua aceito com nome simples.
- **Repetidos:** mesmo código em ISO e/ou `ul.cfg`.
- **4 GB:** avisado quando a unidade é FAT32 ou quando é pasta (sem sistema de arquivos para julgar).
- **Artes:** só `CÓDIGO_TIPO.jpg|png` com tipo `COV COV2 ICO LAB LGO SCR SCR2 BG`. Nome quase certo
  (`slus-20312_cover.jpeg`) vira sugestão de renomear; arte de jogo ausente e jogo sem capa são **Dica** e apontam
  para "Limpar sobras…" e "Completar artes".
- **Artes que o OPL não mostra (0.12.2):** o OPL 1.2.0 Beta 2271 só abre PNG em cores (24 ou 32 bits, ou paleta), com até
  1024 pontos de lado e até 720 × 512 × 4 bytes de memória de vídeo (`src/textures.c`; o JPG saiu em 22/10/2024, commit
  `c5a12a0`). O tipo vem do conteúdo, não da extensão. Todas viram **um** Aviso com Corrigir; as que não dá para ler viram
  outro, sem Corrigir. Vale também para as de PS1 (`XX.Nome.ELF_COV.png`). Regra em `ArtStandard.OplShows`.
- **`ul.cfg`:** tamanho não múltiplo de 64, registro ilegível, parte faltando, parte com tamanho diferente de 1 GiB
  (a última: entre 1 byte e 1 GiB) e partes sem registro (apontam "Apagar sobras…" e dizem que pode ser
  um jogo completo). Com partes no pendrive e o `ul.cfg` sumido ou vazio, é **Problema** e não manda apagar nada.
- **Sistema de arquivos** (só em raiz de unidade): NTFS ou outro é **Problema**; exFAT lembra que pede OPL 1.2+; FAT32
  com bloco diferente de 32 KB é **Dica**.

## Correções

Quatro tipos: criar pasta, mover/renomear arquivo, mover/renomear pasta e converter artes. Nos três primeiros,
`DriveCheckFixer` confere de novo na hora: os dois caminhos dentro da raiz verificada, a origem ainda existe, o destino ainda livre (nunca sobrescreve) e nada é
apagado.

Converter artes (`ArtRepair`): cada arte é convertida para `<nome>.png.part`, a original é copiada para
`ARTES-ORIGINAIS\AAAA-MM-DD` na raiz e conferida pelo tamanho, e só então o arquivo novo entra no lugar. Nome repetido lá
ganha ` (2)`. Se já existe o `.png` do mesmo tipo, ele fica como está e o `.jpg` só é guardado. Uma arte que falha fica como
estava e não para as outras. O programa nunca apaga essa pasta.

A janela pergunta antes de cada uma e verifica de novo depois; ao fechar, a tela Jogos relê o pendrive.

## O que não foi conferido

- Nenhum teste abre a janela de verdade nem usa pendrive real; os testes usam pastas temporárias e ISOs mínimas
  (`TestIsoBuilder`). Falta olhar a janela e rodar num pendrive com problemas de propósito.
- As regras de versão do OPL (exFAT 1.2+, 64 bytes até a 1.1) são as já usadas no kit; não foram reconferidas num PS2.
