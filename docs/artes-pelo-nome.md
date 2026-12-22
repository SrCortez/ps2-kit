# Artes do jogo original, para traduções e mods

Desde 15/12/2026. Achado em teste real: traduções e hacks às vezes trocam o código do disco. A tradução brasileira
"Battle Stadium D.O.N (BR)" tem no `SYSTEM.CNF` o código `MALL_026.04`; as bases de artes (Luden02 e xlenore) só
conhecem o do jogo original japonês, `SLPS_256.75` ("Battle Stadium D.O.N." na lista de títulos `PS2_LIST.csv`).
Antes, "Baixar capas que faltam" respondia "a base de capas não tem este jogo".

## O que o programa faz

Quando a base de artes **não tem nenhuma arte** para o código do jogo, o programa procura na lista de títulos outro
código com o **mesmo nome** e usa as artes dele. Elas são gravadas com o código do jogo do pendrive
(`ART\MALL_026.04_COV.png`), porque é por esse código que o OPL procura. O usuário sempre fica sabendo de onde vieram:
"capas de Battle Stadium D.O.N. (SLPS_256.75)".

Vale nos três caminhos que baixam artes sozinhos:

- aba Jogos, "Baixar capas que faltam": uma janela "Capas do jogo original" lista cada jogo e a origem;
- aba Jogos, ao adicionar um jogo: a linha do jogo na fila diz de onde vieram as artes;
- Atualizar pendrive, "Baixar as artes que faltam": uma linha no resultado final.

A regra fica num lugar só: `src/PS2Kit.Core/Art/ArtByTitle.cs` (com `Games/TitleKey.cs` para comparar nomes e
`TitleDatabase.CodesWithTitle` para procurar na lista).

## Lista de mods (desde 17/12/2026)

O nome não ajuda quando o fã também trocou o nome do jogo. Para esses há uma lista nossa, `listas/artes-de-mods.json`, com o
código do mod e o do jogo original. As imagens continuam vindo da base de sempre. Como sugerir uma linha: `listas/LEIA-ME.md`.

Quando o código do jogo não tem nenhuma arte, a procura segue esta ordem e para no primeiro que tiver (com as artes feitas
para o mod, a ordem completa está na seção seguinte):

1. a lista, pelo código **e** pelo nome;
2. a lista de títulos, pelo nome igual (regras abaixo);
3. a lista, só pelo código. Se a lista tem mods de jogos diferentes com esse código, não usa nenhum.

O código sozinho fica por último porque mods sem relação repetem o mesmo código. Nesse último caso a capa pode ser do jogo
errado, se o mod da pessoa não estiver na lista: por isso a tela sempre diz de onde a capa veio.

A lista só é consultada quando um jogo não tem arte pelo próprio código; nenhuma outra tela espera por ela. Ela vale por um dia
depois de baixada. Se o download falhar (espera de até 10 segundos), só tenta de novo ao abrir o programa outra vez; vale a última
baixada; sem nenhuma, a que vem dentro do programa. Nada é enviado. Código: `Art/ModArtList.cs`.

Sozinha, a lista não resolve coleções de emulador e conversões de outros consoles (Super Mario 64, Donkey Kong Trilogy): não há
jogo original de PS2. Para esses servem as artes feitas para o mod e a capa do jogo de outro console (abaixo); sem elas, a pessoa
escolhe uma imagem do computador.

## Artes feitas para o mod (desde 17/12/2026, parte 2)

A linha da lista pode ter o campo
`artes`, que aponta imagens feitas para o mod e guardadas no repositório, em `listas/artes-de-mods/<pasta>/<TIPO>.png`. Com
ele, `original` e `nomeOriginal` são opcionais (um programa antigo ignora a linha sem `original`, que é o certo para ele). O
formato continua `"versao": 1`. Como sugerir e o que entra: `listas/LEIA-ME.md` e `listas/artes-de-mods/LEIA-ME.md`.

### Leitura

Uma linha que quebra qualquer regra abaixo perde só o campo `artes`; se também não tem `original` (com `nomeOriginal`), sai
inteira.

- `pasta`: só `a-z`, `0-9` e `-`, de 1 a 60 caracteres. O endereço é montado pelo programa (`ModArtList.ArtUri`): a pasta da
  lista (`ProductInfo.ModArtListUrl` sem o nome do arquivo) + `artes-de-mods/<pasta>/<TIPO>.png`. A lista nunca traz endereço,
  então não há como apontar para fora do repositório.
- `arquivos`: de 1 a 8; `tipo` com o nome exato de um tipo (`COV`, `COV2`, `ICO`, `LAB`, `LGO`, `SCR`, `SCR2`, `BG`), sem
  repetir; `sha256` com 64 dígitos hexadecimais (guardado em minúsculas); `bytes` de 1 a 2 MB.
- `autor` e `licenca`: de 1 a 200 caracteres, sem caractere de controle.
- `nomeOriginal` também acha a linha pelo nome, mesmo sem `original`.

### Procura

Só quando o código do jogo não tem nenhuma arte na base e a consulta não falhou por rede. A ordem completa, parando no primeiro
que der arte:

1. a lista, pelo código **e** pelo nome, numa linha **com artes próprias**: usa essas artes. Se a linha também tem `original`,
   os tipos que as artes próprias não trazem vêm do jogo original;
2. a lista, pelo código e pelo nome, numa linha só com `original`;
3. a lista de títulos, pelo nome igual;
4. a lista, só pelo código, valendo também para artes próprias. Como antes, só quando todas as linhas desse código apontam para
   a mesma coisa (mesmo original **e** mesma pasta de artes).

As artes próprias não são consultadas na rede na procura: viram opções com o SHA-256 e o tamanho esperados, e a conferência é
no download.

### Download

- O arquivo só é usado se tiver o tamanho da lista, o mesmo SHA-256, a assinatura de PNG e for uma imagem que o OPL mostra
  (`ArtStandard.OplShows`: colorida e com lado até 1024). Qualquer falha, inclusive o servidor não ter o arquivo, conta como
  "não consegui baixar" (não como "a base não tem"), e nada entra no cache nem no pendrive.
- Cache: na pasta de artes do código do jogo, com o nome `mod-<TIPO>-<16 primeiros dígitos do SHA-256>.png`, para uma arte
  trocada na lista nunca usar o arquivo antigo. O arquivo do cache é conferido de novo antes de usar; estragado, é baixado outra
  vez.
- No pendrive a arte é gravada como qualquer outra: `ART\<código do jogo>_<TIPO>.png`, byte por byte.
- `SCR` e `SCR2` próprias são dois arquivos: as duas entram (antes, a escolha automática pedia duas telas na mesma lista).

### O que a tela diz

Nos três caminhos, a origem aparece como "capas feitas para <nome do mod>, por <autor>" (com original: "..., e as que faltavam
de <jogo original> (<código>)"), em textos próprios, que não falam em "jogo original":

- adicionar jogo: a linha do jogo na fila (`Games_ArtMadeFor`);
- "Baixar capas que faltam": a janela "Capas feitas para mods" (`Fill_MadeForTitle`, `Fill_MadeForHint`);
- Atualizar pendrive: uma linha no resultado final (`Client_ResultArtMadeFor`).

### Guarda do repositório (artes feitas para mods)

`tests/PS2Kit.Core.Tests/Art/ModArtFolderTests.cs` confere `listas/artes-de-mods/` contra a lista: cada pasta e cada arquivo
tem a sua linha e vice-versa; tamanho e SHA-256 batem; a imagem é PNG, passa em `OplShows` e tem o tamanho padrão do tipo
(`ArtStandard.SizeOf`); não há nada além de `TIPO.png` e do `LEIA-ME.md`. Hoje a pasta só tem o `LEIA-ME.md`.

## Capa do jogo de outro console (desde 18/12/2026, parte 3)

Para o mod de PS2 que é um jogo de outro console (um Super Mario 64 rodando no PS2), a linha da lista pode apontar a capa desse
jogo na base `libretro-thumbnails` (as capas do RetroArch, um repositório por console):

```json
"capaDeOutroConsole": { "console": "Nintendo - Nintendo 64", "arquivo": "Super Mario 64 (USA)" }
```

O programa **não adivinha** de que console o mod veio: isso vem escrito na lista. Desenho:
documento interno do projeto. Código: `Art/OtherConsoleCovers.cs`
(download, atalhos, cache, lista de nomes) e `Art/OtherConsoleNames.cs` (chave de título e ordem dos nomes, usadas pela seção
Super Nintendo).

### Leitura

`console` e `arquivo` são lidos como escritos (sem tirar espaços). Fora da regra, a linha perde só esse campo; se também não
tem `original` nem `artes`, sai inteira. A linha vale com pelo menos um de `original`, `artes`, `capaDeOutroConsole`.

- `console`: o nome do sistema como a base escreve (`Nintendo - Nintendo 64`), de 1 a 80 caracteres, só letras ASCII, dígitos,
  espaço, `-` e `.`; não começa nem termina com espaço ou ponto; sem `..`. O repositório é esse nome com `_` no lugar de cada
  espaço. Um console que não existe na base dá 404, e a capa fica como "a base não tem".
- `arquivo`: o nome do arquivo em `Named_Boxarts`, **sem** `.png`, de 1 a 200 caracteres, sem caractere de controle, sem
  `/ \ : * ? " < > |`, sem começar com ponto. Os nomes seguem o No-Intro e trocam `&`, `*`, `/`, `:`, o acento grave, `<`, `>`, `?`, `\`, `|` e `"` por `_`.
- Os dois entram no endereço com `Uri.EscapeDataString`:
  `https://raw.githubusercontent.com/libretro-thumbnails/<repo>/master/Named_Boxarts/<arquivo>.png`.

### Procura

Na mesma ordem da seção anterior: onde contava "linha com `artes`", conta "linha com `artes` ou `capaDeOutroConsole`". Tipo por
tipo: arte feita para o mod → capa de outro console (só `COV`) → artes do `original`. Com duas linhas do mesmo nome, vem
primeiro a com `artes`, depois a com `capaDeOutroConsole`, depois as outras. Nada é pedido à rede na procura.

### Download

- Um arquivo por vez, na hora, para o cache da pessoa: `<cache>/art/outros-consoles/<repo>/<16 primeiros dígitos do SHA-256 do
  nome pedido>.png`, escrito inteiro ou nada. Só vale se começar com a assinatura de PNG; estragado, é baixado de novo por cima.
- Muitos arquivos da base são **atalhos**: pelo endereço `raw`, devolvem um texto curto com o nome do arquivo de verdade. Um
  texto de até 400 bytes, UTF-8 válido, de uma linha, que termina em `.png` e cumpre a regra de `arquivo` é seguido na mesma
  pasta, **no máximo duas vezes**. Qualquer outra coisa é falha.
- 404 ou 410 é "a base não tem"; o resto (rede, tempo, limite de pedidos, resposta que não é PNG) é "não consegui baixar".
- A capa é **sempre redesenhada** para o tamanho do tipo (a capa americana é deitada, a do OPL é em pé), com a regra de sempre
  do conversor: diferença de proporção acima de 12 % entra inteira, com faixas pretas.

### O que a tela diz

A origem aparece como "capa do jogo de <console> (<arquivo>), da base libretro-thumbnails" (com arte feita para o mod ou com o
original, as partes são juntadas com ", e "). Usa os mesmos lugares das artes feitas para o mod, cujos textos foram reescritos
para valer nos dois casos: "usei o que a lista do PS2 Kit indica" (a lista indica; a capa é da base, e o texto diz qual).

## Regras (conservadoras: capa errada é pior que nenhuma)

- **Nunca** quando o código do jogo já tem alguma arte na base, nem quando a consulta do próprio código falhou por falta
  de internet (isso não quer dizer que a base não tem o jogo).
- Só nome **igual** depois de normalizar. Normalizar = minúsculas; sem acentos; sem o que está entre `()`, `[]` ou `{}`
  ("(BR)", "(USA)", "(DUB)", "[PT-BR]"); sem as palavras de tradução no **fim** do nome (tradução, traduzido(a),
  dublado(a), legendado(a), pt, br, ptbr, português); ponto e apóstrofo juntam as letras ("D.O.N" = "D.O.N."); o resto da
  pontuação e os espaços não contam ("Spider-Man" = "Spider Man"). Nome que vira vazio, ou que é só um código, não procura.
  Não há "parecido": "Tekken 4" nunca acha "Tekken 5", nem "Final Fantasy X" acha "Final Fantasy X-2".
- Vários códigos com o mesmo nome (uma região cada): vale o primeiro **que tem arte na base**, na ordem EUA (SLUS, SCUS),
  Europa (SLES, SCES), Japão (SLPS, SLPM, SCPS, SCAJ), depois os outros; dentro da região, pela ordem do código. No
  máximo 4 códigos são consultados (cada um é uma rodada de pedidos à base).
- Não vale para jogos de PS1 (outra base, outra lista).
- Na tela Atualizar pendrive, o nome usado é o que o programa mostra para o jogo (do pendrive ou, para jogo novo, o
  nome escolhido para ele).

## O que ficou de fora

- A janela de escolher artes (dois cliques no jogo) ainda mostra só as artes do próprio código (nem as do original, nem as
  feitas para o mod, nem a capa de outro console). Quando a base não tem
  nada, o usuário pode escolher uma imagem do computador, como antes. Mostrar ali as artes achadas pelo nome é o próximo
  passo natural (o `ArtByTitle.LookupAsync` já devolve tudo o que a janela precisaria).
- Se o nome do arquivo no pendrive for muito diferente do nome da lista (outro idioma, subtítulo trocado), nada é achado:
  de propósito.
