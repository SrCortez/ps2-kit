# Changelog do PS2 Kit

Todas as mudanças de cada versão, a mais nova primeiro. A lista completa, com mais detalhes para quem usa o
programa, fica em [docs/site/novidades.md](docs/site/novidades.md).

O número da versão fica num lugar só: `Directory.Build.props`. A tela **Sobre** (em Configurações) mostra esse número.

## [Ainda não lançado]

- Nada ainda.

## [0.14.1] — 2026-12-14 (versão de testes)

- **Jogos que sumiam da lista do OPL em pendrive exFAT**: o programa gravava só o nome (`Tekken 5.iso`), e o OPL mais novo não
  mostra esses jogos. Agora o código vai sempre na frente (`SLUS_210.59.Tekken 5.iso`), em exFAT e em FAT32. Conferido no OPL
  dentro de um emulador, não num PS2.
- **Pendrive já montado:** use **Padronizar nomes** na aba Jogos, ou **Verificar pendrive**, para pôr o código nos jogos que
  estão sem. O Verificar pendrive agora avisa também dos jogos compactados (`.zso`) sem código.
- A opção de gravar sem o código continua na aba Jogos, desmarcada e com aviso.

## [0.14.0] — 2026-12-14 (versão de testes)

- **Cheat de tela larga** (janela Cheats): o botão **Procurar cheat de tela larga** busca na internet o cheat que abre aquele
  jogo em 16:9, mostra o que vai entrar e só junta à lista quando você manda. Avisa quando o cheat é de outra edição do jogo.
  Os cheats são da comunidade (coleção OPL-Widescreen-Cheats), com os créditos dos autores mantidos. Ainda não conferido num PS2.
- A tela larga entra separada da Mastercode, para dar para desligar no PS2. Ao importar ou colar um arquivo com as duas coisas
  juntas, o programa oferece separar.
- Salvar cheats guarda uma cópia do arquivo anterior (`.cht.bak`) e não apaga mais os comentários do arquivo.

## [0.13.0] — 2026-12-14 (versão de testes)

- **Temas do OPL** (aba nova): mostra os temas de PS2 do site ThemeLab PS com imagem, autor e licença, baixa o escolhido,
  confere o arquivo e põe no pendrive. Também instala um zip ou uma pasta que você já tem e remove temas. O tema que sai é
  guardado na pasta `TEMAS-GUARDADOS` do pendrive. Ainda não conferido num PS2.

## [0.12.2] — 2026-12-13 (versão de testes)

- **Capas que não apareciam**: o OPL novo (o que a aba Apps instala) só abre imagem PNG, e o programa ainda gravava em JPG
  as capas que vinham assim. Agora toda arte é gravada em PNG: a baixada, a do computador e a de uma pasta de artes.
- **Imagem do computador**: JPG, imagem grande demais ou em tons de cinza é ajustada ao tamanho daquela arte, sem esticar.
  A imagem original não é mudada.
- **Verificar pendrive** aponta as artes que o OPL novo não mostra, também as de PS1. **Corrigir** converte todas de uma vez e
  guarda as originais na pasta `ARTES-ORIGINAIS` do pendrive. Artes estragadas também são apontadas.

## [0.12.1] — 2026-12-13 (versão de testes)

- **Correção importante para jogos em partes**: quando o `ul.cfg` (a lista desses jogos) sumia ou ficava vazio, o programa
  chamava os jogos de "sobras de uma cópia interrompida" e oferecia apagá-los. Agora ele avisa que a lista sumiu, diz o que
  fazer e não oferece apagar.
- **Apagar sobras…**: só aparece quando a lista existe. A pergunta diz quais jogos são, que podem estar completos e que os
  arquivos não vão para a Lixeira.
- **Limpar sobras…** e **Verificar pendrive**: capa, configuração e cheat de um jogo em partes que está fora da lista não
  contam mais como sobra.
- **Atualizar pendrive**, com formatação: as partes de um jogo fora da lista já vêm marcadas para guardar.

## [0.12.0] — 2026-12-12 (versão de testes)

- **Aviso de versão nova**: ao abrir, o programa consulta a página de versões no GitHub (no máximo uma vez por dia) e,
  se houver versão mais nova, mostra uma faixa com **Ver o que mudou** (abre a página no navegador) e **Agora não**.
  Nada é baixado nem instalado. Vem ligado; desliga em Configurações → Sobre, e desligado não consulta nada.
- Tela Jogos: botão **Converter vários…**, que converte vários jogos do pendrive de ISO para ZSO ou de ZSO para ISO de
  uma vez. Mostra o espaço necessário, começa pelos menores, dá para cancelar, um erro não para os outros e no fim há um
  resumo com o espaço ganho.
- Erros mais claros: pendrive cheio no meio da conversão fala de espaço (antes mandava conferir se estava conectado);
  `.bin` cortado diz que o arquivo está incompleto; `.bin` com músicas e sem `.cue` pede o `.cue`; erros do `.cue` não
  falam mais de PS1 em jogo de PS2; o aviso de jogo fragmentado em ZSO não fala mais de "OPL antigo".
- Copiar um `.zso` como ZSO pede o espaço do arquivo, não o da ISO descomprimida.

## [0.11.0] — 2026-12-11 (versão de testes)

- Atualizar pendrive, passo 3: botão **Ampliar lista** ao lado da busca do Acervo. A lista ocupa a largura toda e
  esconde a escolha do modo e a coluna "No pendrive"; a busca, os "Marcados" e a barra de espaço continuam. **Voltar ao
  normal** desfaz, e sair do passo 3 também.
- A busca do Acervo mostra, apagado, "Digite aqui para buscar" enquanto está vazia.

## [0.10.1] — 2026-12-10 (versão de testes)

- Verificar pendrive avisa de ISO com nome simples (`Tekken 5.iso`) também em exFAT: as betas recentes do OPL
  (1.2 em diante) não mostram esse jogo. O botão Corrigir renomeia para `CÓDIGO.Nome.iso`, com o código lido do
  `SYSTEM.CNF` do próprio disco; se o disco não for lido ou o nome novo já existir, não renomeia.

## [0.10.0] — 2026-12-09 (versão de testes, não publicada)

- Novo botão **Verificar pendrive…** na tela Jogos: confere se o pendrive (ou a pasta de teste) está organizado como o
  OPL espera e explica cada problema em português simples, sem mudar nada. Olha as pastas (`DVD`, `CD`, `ART`, `CFG`,
  `VMC`, `CHT`, `THM`, `APPS`) faltando ou com nome errado, jogos fora do lugar (CD em `DVD` e o contrário, ISO na
  raiz ou em subpasta), arquivos que não são ISO, código errado ou faltando no nome, nome longo demais, jogo repetido,
  arquivo de 4 GB em FAT32, artes com nome fora do padrão ou sem jogo, jogos sem capa, `ul.cfg` estragado e jogos
  divididos com parte faltando ou cortada, e o formato do pendrive (NTFS, exFAT, tamanho do bloco do FAT32).
- Onde é seguro aparece **Corrigir** (criar pasta, renomear ou mover; nunca apaga nem sobrescreve), sempre perguntando
  antes.

## [0.9.0] — 2026-12-08 (versão de testes)

Primeira versão publicada, marcada como de testes: a formatação, a cópia de jogos e a instalação dos apps foram
conferidas num pendrive de verdade, mas nada foi aberto ainda num PS2 ou PS3.

- Formata pendrive, cartão ou HD externo USB para PS2 (exFAT ou FAT32) ou PS3 (FAT32), só depois de você digitar a
  letra do disco, e nunca mexe no disco do Windows. Testa se o pendrive é falsificado.
- Coloca jogos de PS2 (ISO ou ZSO) com o nome certo para o OPL, copiando com segurança, e parte em pedaços de 1 GB para
  o OPL antigo. Baixa as capas e as outras artes.
- Coloca jogos de PS1 para o POPStarter (.cue com .bin, .zip ou .vcd).
- Instala e atualiza o OPL, o wLaunchELF e o Cheat Device, sempre da fonte oficial.
- Aba **Atualizar pendrive** para quem já tem jogos, com backup antes de mexer.
- Configuração de cada jogo, cartões de memória virtuais (VMC) e cheats.
- Converte entre ISO e ZSO e cria a ISO direto do disco do jogo de PS2.
- Tela **Sobre** com a versão, a origem dos arquivos baixados e as licenças.
