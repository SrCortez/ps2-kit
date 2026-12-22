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
- **Nome:** o OPL antes da 0.9.3 só lista `CÓDIGO.Nome.iso`; o nome tem até 64 bytes (OPL 0.9 a 1.1,
  `GameFileName.IsoTitleMaxBytes`). O nome proposto vem de `GameFileName.ForIso`, o mesmo do resto do kit. O código
  do nome é comparado com o `BOOT2` do `SYSTEM.CNF` (leitura ISO9660, nunca UDF).
- **Jogo com nome simples (0.10.1; `.zso` desde a 0.14.1):** nas betas recentes do OPL (ex.: 1.2.0 beta 2271) um `.iso` ou `.zso` sem
  o prefixo `CÓDIGO.` não aparece na lista (issues #1749, #1805 e #1812 do Open-PS2-Loader; o isofs não implementa
  `lseek64` depois de uma mudança no ps2sdk; correção no PR #1808, sem merge em 10/12/2026). Por isso todo jogo
  sem código no nome vira aviso, e o nome proposto é sempre `CÓDIGO.Nome`, com a mesma extensão. Sem leitura do `SYSTEM.CNF` ou com o
  destino já existente, não há botão Corrigir.
- **Repetidos:** mesmo código em ISO e/ou `ul.cfg`.
- **4 GB:** avisado quando a unidade é FAT32 ou quando é pasta (sem sistema de arquivos para julgar).
- **Artes:** só `CÓDIGO_TIPO.jpg|png` com tipo `COV COV2 ICO LAB LGO SCR SCR2 BG`. Nome quase certo
  (`slus-20312_cover.jpeg`) vira sugestão de renomear; arte de jogo ausente e jogo sem capa são **Dica** e apontam
  para "Limpar sobras…" e "Completar artes".
- **Artes que o OPL não mostra (0.12.2):** o OPL 1.2.0 Beta 2271 só abre PNG em cores (24 ou 32 bits, ou paleta), com até
  1024 pontos de lado e até 720 × 512 × 4 bytes de memória de vídeo (`src/textures.c`; o JPG saiu em 22/10/2024, commit
  `c5a12a0`). O tipo vem do conteúdo, não da extensão. Todas viram **um** Aviso com Corrigir; as que não dá para ler viram
  outro, sem Corrigir. Vale também para as de PS1 (`XX.Nome.ELF_COV.png`). Regra em `ArtStandard.OplShows`.
- **`ul.cfg` (Etapa 3, ainda sem versão):** a área "Jogos divididos" usa o mesmo exame do conserto (`UlRepair.Examine`).
  Achados: partes completas sem registro (Problema), partes sem registro que não fecham um jogo (Aviso), registro sem
  nenhuma parte, nome que não confere com as partes, quantidade de partes errada (Problema), mídia CD em vez de DVD ou
  valor desconhecido (Aviso), DVD com tamanho de CD (Dica, desmarcada na janela), registro repetido (Aviso), registro
  estragado (Problema), pedaço sobrando no fim do arquivo (Aviso), parte faltando ou com tamanho errado (Problema, sem
  conserto), disco maior que a soma das partes ("Falta o fim", Problema, sem conserto), registro com mais partes do que
  há e a última inteira (Problema, sem conserto), registro com várias cópias soltas do código (Problema, sem conserto),
  conserto que parou no meio. Com um conserto parado, só esse achado aparece na área, e ele manda para "Devolver o ul.cfg
  antigo…" (Corrigir e Recuperar recusam até lá). Partes sem registro que não fecham um jogo não mandam mais para "Apagar
  sobras…". Com partes no pendrive e o `ul.cfg` sumido ou vazio, é **Problema** e o texto manda para Corrigir ou "Recuperar jogos",
  nunca para apagar. Em exFAT, cada jogo em partes saudável vira **Dica** com Corrigir = voltar para ISO.
- **Sistema de arquivos** (só em raiz de unidade): NTFS ou outro é **Problema**; exFAT lembra que pede OPL 1.2+; FAT32
  com bloco diferente de 32 KB é **Dica**.

## Correções

Seis tipos: criar pasta, mover/renomear arquivo, mover/renomear pasta, converter artes, consertar a lista de jogos em
partes e voltar um jogo em partes para ISO. Nos três primeiros,
`DriveCheckFixer` confere de novo na hora: os dois caminhos dentro da raiz verificada, a origem ainda existe, o destino ainda livre (nunca sobrescreve) e nada é
apagado.

Converter artes (`ArtRepair`): cada arte é convertida para `<nome>.png.part`, a original é copiada para
`ARTES-ORIGINAIS\AAAA-MM-DD` na raiz e conferida pelo tamanho, e só então o arquivo novo entra no lugar. Nome repetido lá
ganha ` (2)`. Se já existe o `.png` do mesmo tipo, ele fica como está e o `.jpg` só é guardado. Uma arte que falha fica como
estava e não para as outras. O programa nunca apaga essa pasta.

Consertar a lista (`FixKind.RepairUl`): todos os achados com conserto abrem a mesma janela, "Consertar a lista de jogos em
partes", que é a simulação; não há a pergunta simples antes. Quando há conserto guardado, aparece embaixo o botão
**"Devolver o ul.cfg antigo…"**, que pergunta com a data e hora. Detalhes em `docs/formato-ul-cfg.md`.

Voltar para ISO (`FixKind.UlToIso`): fecha a janela e a tela Jogos faz a pergunta, o progresso e o Cancelar de "Voltar para
ISO…". Se o jogo já não está na lista relida, diz que não achou.

A janela pergunta antes de cada uma e verifica de novo depois; ao fechar, a tela Jogos relê o pendrive. O texto do topo diz
que arquivo de jogo só é apagado quando um jogo em partes vira ISO, e depois de a ISO ser conferida.

## O que não foi conferido

- Nenhum teste abre a janela de verdade nem usa pendrive real; os testes usam pastas temporárias e ISOs mínimas
  (`TestIsoBuilder`). Falta olhar a janela e rodar num pendrive com problemas de propósito.
- As regras de versão do OPL (exFAT 1.2+, 64 bytes até a 1.1) são as já usadas no kit; não foram reconferidas num PS2.
