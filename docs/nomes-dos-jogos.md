# Nomes dos jogos: antigo e novo

Conferido em 02/12/2026. Fontes: código do OPL (`ps2homebrew/Open-PS2-Loader`, `supportbase.c`/`.h` das tags 0.8, 0.9,
0.9.2, 0.9.3, v1.0.0, v1.1.0 e `master`) e os textos e o registro de mudanças embutidos no `OPL_Manager.exe` v24.

## Os dois formatos (ISO inteira)

| Formato | Exemplo | De onde o OPL tira o código |
|---|---|---|
| Antigo | `SLUS_210.59.Tekken 5.iso` | do nome do arquivo |
| Novo | `Tekken 5.iso` | do `SYSTEM.CNF` dentro da ISO (guarda a lista em `games.bin`) |

O OPL decide assim: nome com 17 letras ou mais, `_` na 5ª posição e `.` na 9ª e na 12ª = antigo. Qualquer outro `.iso` = novo.

## Versão do OPL × formato × tamanho do título

O título é o nome sem o código e sem `.iso`. Passou do limite, o OPL **não lista** o jogo.

| OPL | Antigo | Novo | Título |
|---|---|---|---|
| 0.8 | sim | não | 32 |
| 0.9 a 0.9.2 | sim | não | 64 |
| 0.9.3, 1.0, 1.1 | sim | sim | 64 |
| 1.2.0 beta (`master`) | sim | sim | 160 |

`.zso` só aparece no código da 1.2. Jogo em partes (`ul.cfg`) tem regra própria (título de 32 bytes) e não usa nada disto.
As artes (`ART\<CÓDIGO>_COV.png` etc.) levam o código nos dois formatos.

## Critérios do OPL Manager

- v17 (2015): passou a aceitar ISO só com o nome. v18 (2016): opção de trocar o formato. v20 (2017): o padrão voltou a ser
  o antigo. v21.6 (2019): liberou o novo outra vez.
- É uma escolha do usuário em "Change ISO naming format", não uma decisão automática. Na instalação conferida está em novo
  (`ISO_USE_OLD_NAMING_FORMAT=False`).
- Opção `ISO_FORCE_NAMING_FORMAT`: marca como inválido quem não usa o formato escolhido.
- Marca como inválido título com mais de 32 letras ou com caractere não permitido. O 32 coincide com o limite do OPL 0.8;
  que essa seja a razão é inferência nossa.
- Tem ferramenta para converter os arquivos de um formato para o outro.

## O que o PS2 Kit faz

- Lê os dois. Na aba Jogos, grava o que estiver marcado em "Nomes novos".
- Sugestão automática (aba Jogos): segue a maioria das ISOs do pendrive; sem ISOs, FAT32 = antigo, os outros = novo.
- **O título vem do nome do arquivo do acervo (desde 04/12/2026).** O programa tira o código do começo do nome do
  arquivo e mantém o resto, inclusive "(BR)", "[Tradução]" e "Disc 1". Formas de código aceitas, com ou sem espaço
  depois: `SLUS_203.12.Nome`, `SLUS_203.12 Nome`, `SLUS-20312 Nome`, `SLUS20312 - Nome`, `[SLUS-20312] Nome` e
  `(SLUS-20312) Nome`. O banco de títulos só entra quando o nome fica vazio ou vira só o código; se o banco também não
  tem o jogo, usa o código. Antes, o banco passava na frente e trocava o nome do acervo (o "(BR)" se perdia). Vale para
  as abas Jogos e Atualizar pendrive. Os arquivos do acervo só são renomeados quando você pede, em "Organizar nomes do acervo" (abaixo).
- **O formato segue o sistema de arquivos do pendrive, na aba Atualizar pendrive (desde 04/12/2026):**

  | Pendrive | Jogo inteiro | Jogo partido (`ul.cfg`) |
  |---|---|---|
  | exFAT | `Nome.iso` (formato novo; pede OPL 1.2 ou mais novo, ver a tabela acima) | só se já estava em `ul` |
  | FAT32 e os outros | `CÓDIGO.Nome.iso` (formato antigo; serve em todo OPL) | nome do `ul.cfg`, até 32 letras sem acento |

  - Em "Manter alguns", vale o sistema escolhido em "Formatar como"; em "Somente adicionar", o sistema de agora.
  - Unidade sem sistema conhecido (pasta de teste): formato antigo.
  - **Um jogo que já está em `ul` continua em `ul`**, em qualquer sistema e nos dois modos. Juntar `ul` numa ISO
    inteira fica para uma fase futura.
  - **Correção recusada mantém o nome:** só troca de nome o jogo cuja correção foi aceita no passo 2. Quem recusou
    volta com o nome exato que tinha. Em "Manter alguns" com troca de sistema, o jogo que fica sem correção proposta
    adota o formato do sistema novo, a não ser que dois nomes novos ficariam iguais: aí os dois mantêm o nome de hoje.
  - As artes continuam `ART\CÓDIGO_TIPO.png` nos dois formatos.
  - O `.zso` segue o mesmo formato e mantém a extensão.
- **Nome repetido no formato novo:** sem o código no nome, dois jogos de códigos diferentes podem ter o mesmo título. O
  programa sugere um nome com o código no fim (`Tekken 5 (SLUS_209.99)`), que dá para editar; enquanto os dois
  nomes forem iguais, não deixa continuar. Se o **código** é o mesmo, só avisa que o espaço é gasto em dobro e as artes
  são as mesmas (bloqueia apenas se o nome final também for igual, ou se as duas cópias iriam para o `ul`).
- **No passo 2 ("Corrigir")**, o exame usa o mesmo formato: no exFAT, o nome com código na frente está fora do padrão e
  a proposta é `Nome.iso`; no FAT32 é o contrário. O motivo mostrado cita o sistema.
- Corta o título em 64 **bytes** UTF-8 (letra com acento conta 2). Antes de 02/12/2026 cortava em 160 letras no nome
  inteiro: um título entre 65 e 144 letras sumia até o OPL 1.1. Na base, 372 de 11.507 títulos passam de 64.
- No nome só com o título (exFAT), um título igual a um nome reservado do Windows (`CON`, `PRN`, `AUX`, `NUL`,
  `COM1`–`COM9`, `LPT1`–`LPT9`) ganha um `_` logo depois dessa palavra (`Aux_.iso`): sem isso o Windows abriria um
  dispositivo em vez de criar o arquivo. Com o código na frente o nome nunca é reservado.
- **Banco de títulos sem internet:** se o banco não pôde ser baixado (e não há cópia guardada), o programa segue sem
  ele e tenta baixar de novo cerca de um minuto depois, na próxima vez que precisar; não é mais preciso fechar e abrir
  o programa. As telas Jogos e Atualizar pendrive usam o mesmo banco, baixado uma vez só.
- A escolha vale enquanto a unidade está selecionada; não fica gravada.
- **Ainda não faz:** avisar título acima de 32 para OPL 0.8; converter os nomes de todos os jogos de uma vez na aba
  Jogos (na aba Atualizar pendrive o passo 2 já converte, jogo a jogo, o que você aceitar).
- Não conferido num PS2, nem o formato novo do exFAT (`Nome.iso`) num OPL de verdade.

## Organizar nomes do acervo (desde 05/12/2026)

Em **Configurações**, na caixa da pasta do acervo, o botão **Organizar nomes do acervo…** renomeia as ISOs da pasta
para um nome só e o botão **Desfazer a última organização** põe tudo de volta. Como o título que vai para o pendrive
vem do nome do arquivo do acervo, arrumar uma vez ali arruma todos os pendrives montados dali em diante.

**O formato:** `CÓDIGO.Título Marcas.iso`, por exemplo `SLUS_213.06.Ghost Rider (BR) (DUB).iso`.

- O **código** vem do disco (o que o programa leu dentro da ISO), nunca do nome. Se o código do nome não bate com o do
  disco, vale o do disco (o motivo na prévia diz "o código do nome não é o do disco").
- O **título** é o do nome do arquivo (sem o código do começo). Se não sobra nada, usa o banco de títulos; se nem o
  banco tem o jogo, o arquivo fica como está. Sem internet o banco não entra, e o resto segue.
- **Sem corte de tamanho:** o corte de 64 letras do OPL acontece só ao gravar no pendrive.
- **As marcas do fim** (só o trecho final do título, sem diferenciar maiúsculas) são escritas sempre do mesmo jeito:

  | Escrito hoje | Fica |
  |---|---|
  | `BR`, `PT BR`, `PT-BR`, `PTBR`, `(PT-BR)`, `(PT BR)`, `[BR]`, `- BR` | `(BR)` |
  | `Dub PT BR`, `- Dub PT BR`, `DUB BR`, `BR DUB`, `(Dublado)`, `Dublado` | `(BR) (DUB)` |
  | `(BR) (DUB)`, `(BR)`, `(DUB)`, `(DUB IA)`, `(USA)`, `(PT)`, `(BR-USA)`, `(v2.01)` e outras entre parênteses | como estão |

  Um `-` ou espaço sobrando antes da marca sai. `(PT)` não vira `(BR)`: pode ser de Portugal.

**A prévia:** uma janela com uma linha por troca (caixa marcada, nome atual, nome novo, pasta e o motivo). Só os
marcados são renomeados. Embaixo, os arquivos que **ficam como estão**, com o porquê: não li o código do disco, já
existe um arquivo com esse nome (os dois ficam de fora quando dois jogos iriam para o mesmo nome) ou o nome ficaria
grande demais para o Windows. Quando já existe um "Desfazer" de uma organização anterior, a janela avisa que organizar
de novo o substitui. Quando o "Desfazer" guardado é de **outra pasta de acervo** (ou não pôde ser lido), a janela também
avisa, com um texto próprio: organizar aqui o substitui, e quem ainda precisar dele deve cancelar, escolher a pasta
anterior e desfazer lá primeiro.

**O que não muda:** o conteúdo do título (abreviações, `, The` no fim, maiúsculas, região, versão), a pasta em que o
arquivo está, o conteúdo das ISOs, e qualquer arquivo que não seja `.iso`. Nada é apagado nem movido de pasta, e o
programa nunca sobrescreve um arquivo.

**Desfazer:** cada troca é anotada em `dados\organizacao-acervo.json` como **pendente antes** de ser feita e confirmada
depois, então uma queda no meio ainda deixa desfazer tudo o que já foi trocado, inclusive a troca que estava em curso
(o Desfazer olha na pasta qual dos dois nomes existe; um arquivo que ficou com o nome intermediário
`….ps2kit-tmp.iso`, de uma troca só de maiúsculas, volta ao nome original). O registro da organização anterior só é
substituído depois que a **primeira troca da rodada nova** foi feita; se nada for trocado, ele volta a ser exatamente o
que era. Antes de trocar, o programa confere cada troca (as duas pontas `.iso`, na mesma pasta, dentro do acervo) e
recusa a que não passa; ao ler o registro, uma troca que não passa nessa conferência é descartada sozinha, sem invalidar
as outras. A pasta do acervo pode ser a raiz de uma unidade (`E:\`). Desfazer volta da última troca para a primeira; o arquivo que mudou
depois da organização (sumiu, ou o nome antigo já está ocupado) não é mexido e vai para o relatório. Ele só vale para
a pasta do acervo em uso. Depois de organizar ou desfazer, o índice do acervo ganha os nomes novos sem reler as ISOs
e a aba Atualizar pendrive esquece a lista do acervo que já tinha lido (evento `LibraryRenamed`, separado do
`LibraryChanged` da troca de pasta) e lê de novo na próxima vez que chega ao passo 3 (ou na hora, se já estiver nele),
para os caminhos novos valerem. Sem isso, um jogo renomeado marcado ali falharia por o arquivo antigo não existir.

**Quando o programa não deixa:** com um trabalho do pendrive pela metade (ele guarda caminhos do acervo), com a aba
Atualizar pendrive no meio de um pendrive (do passo 2 em diante, ou rodando; a mensagem manda terminar o trabalho ou
clicar em "Novo trabalho" lá), e enquanto outra organização está rodando. Durante a organização, as abas Atualizar
pendrive, Jogos e Formatar ficam travadas. O mesmo vale para Desfazer.

**Registro de desfazer:** um registro cujas trocas saiam da pasta do acervo, mudem de pasta ou não terminem em `.iso`
é tratado como ilegível (Desfazer desligado). Uma organização em que nenhuma troca dá certo mantém o "Desfazer" anterior.

**Exceção à regra do disco:** é o único lugar em que o programa grava em disco que não é USB/SD, e só para trocar o
nome de `.iso` dentro da pasta do acervo escolhida.
