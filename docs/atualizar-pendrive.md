# Atualizar pendrive

Este documento descreve a aba como ela está hoje, o que o programa grava e o porquê de cada decisão.

## O que a aba faz

A aba **Atualizar pendrive** serve para o pendrive (ou HD) que já está cheio de jogos, quando a ideia é
tirar alguns, deixar outros e pôr jogos novos. Antes era preciso copiar tudo para o PC, formatar e copiar de volta,
com medo de os jogos voltarem fragmentados e de perder algum. Agora o programa faz esse vai-e-vem sozinho, com
conferência, e você só escolhe.

Ela é a **página inicial** do programa. O menu fica na ordem **Atualizar pendrive, Jogos, Formatar, Configurações**. A
aba **Unidade** não existe mais: a escolha do pendrive passou para uma caixa no topo de Atualizar pendrive e de Jogos.

### A caixa do pendrive

- Fica no topo de **Atualizar pendrive** e de **Jogos**. Cada item mostra nome, letra, tamanho total e espaço livre. Só
  entram unidades USB ou cartão, com as mesmas regras de antes.
- A escolha é **uma só** para as duas abas: escolher numa aba escolhe na outra. A aba Formatar continua com a lista
  própria de discos.
- Botões: **Atualizar lista**, **Usar pasta (teste)…** e **Abrir no Explorer** (só abre a raiz do pendrive, não grava
  nada; fica desligado sem pendrive escolhido). Sem pendrive escolhido, a tela mostra "Escolha o pendrive na caixa
  acima." e nada mais.
- **Trava nas duas abas.** A caixa fica travada enquanto o assistente está do passo 2 ao 4 (inclusive trabalhando) ou
  enquanto algo está rodando (cópia na aba Jogos, leitura de ISOs, formatação). Em Jogos, durante os passos 2 a 4 de
  Atualizar pendrive, o texto diz que o pendrive está em uso e que é preciso terminar o trabalho ou usar **Novo
  trabalho** para trocar; gravar jogos na aba Jogos também fica travado, porque a leitura do passo 1 ficaria velha.

O pendrive do trabalho é o que está escolhido nessa caixa. São dois modos:

- **Somente adicionar:** o pendrive não é formatado. O programa arruma nomes e artes no próprio pendrive e grava os
  jogos novos. Não faz backup.
- **Manter alguns:** o programa guarda uma cópia conferida dos jogos que ficam, formata o pendrive, devolve os jogos
  que ficam (um por vez, pela cópia segura que evita fragmentar) e depois grava os jogos novos e as artes.

O assistente tem **quatro passos**, e dá para voltar a qualquer um deles antes de começar o trabalho (os antigos
passos 3 e 4 viraram um só):

1. **Ler:** lista o que há no pendrive (jogos, artes, pastas do OPL, arquivos estranhos).
2. **Corrigir:** mostra o que está errado (nome fora do padrão, arte faltando, jogo repetido, arquivo estranho) e deixa
   escolher o que corrigir, inclusive escolher artes à mão. O padrão de nome é o do sistema de arquivos que o pendrive
   tem agora (ver "Como o programa dá nome aos jogos"). Sem nada a corrigir, o programa pula direto para o passo 3.
3. **Escolher:** uma tela só (ver "A tela Escolher").
4. **Conferir e fazer:** resumo em blocos, escolha da unidade de backup (só em "Manter alguns") e o botão **Começar**
   (ver "A tela Conferir e fazer").

**Conserto do `ul.cfg` parado no meio** (`StickReading.UlRepairInterrupted`, revisão de 17/12/2026): os dois modos recusam
antes de mexer em qualquer coisa (é um problema do plano, e `ClientJobRunner.StartAsync` confere de novo antes do primeiro
passo) e mandam usar "Devolver o ul.cfg antigo…" no Verificar pendrive. Sem o registro do conserto, as metades de um jogo
renomeado pareceriam sobras. A tela Formatar continua possível. Sem conserto parado, a pasta `PS2KIT` (cópias do
`ul.cfg` guardadas pelo conserto) vem marcada para ficar em "Manter alguns" (`StrayEntry.KeepByDefault`).

Até apertar **Começar** nada é gravado no pendrive. Só os dados do próprio programa (configurações, índice do
acervo, cache de títulos e de artes) vão para a pasta `dados`.

A aba **Configurações** guarda a pasta do acervo (onde ficam as ISOs do computador). Na mesma caixa há dois botões:
**Organizar nomes do acervo…** (prévia com caixas, depois renomeia as ISOs marcadas para `CÓDIGO.Título (BR) (DUB).iso`)
e **Desfazer a última organização** (volta os nomes; fica desligado quando não há o que desfazer). Os dois ficam
desligados sem pasta do acervo e durante a organização, e os dois se recusam se houver um trabalho do pendrive pela
metade ou se esta aba estiver no meio de um pendrive (do passo 2 em diante, ou rodando). Enquanto organiza,
Atualizar pendrive, Jogos e Formatar ficam travadas. Depois de organizar ou desfazer, esta aba esquece a lista do acervo
que já lera e lê de novo no passo 3 (`LibraryRenamedAsync`), para os caminhos novos valerem. Os formatos e as marcas estão em
`docs/nomes-dos-jogos.md` ("Organizar nomes do acervo").

### A tela Escolher

- **No topo:** o modo ("Somente adicionar" ou "Manter alguns"); em "Manter alguns", também **Formatar como**, porque o
  formato muda o espaço (no FAT32 o jogo grande vai para o `ul`) e o formato do nome.
- **Esquerda, "No pendrive":** em "Manter alguns", cada jogo tem a caixa "fica"; as pastas do OPL e os arquivos soltos
  ficam num bloco recolhido embaixo. As pastas do OPL são `VMC`, `CFG`, `CHT`, `POPS`, `APPS`, `THM`, `LNG` e também
  `BOOT` (por onde vários PS2 abrem o OPL pelo pendrive), `OPL` (a configuração dele) e `POPSTARTER` (os arquivos do
  PS1 em exFAT); todas começam marcadas. Em "Somente adicionar" não há caixas: todos os jogos ficam. Jogo sem código, em
  "Manter alguns", começa desmarcado e a linha diz por quê ("Sem código: não pode ir para o backup e será apagado na
  formatação.").
- **Direita, "Acervo":** a busca por palavra na pasta de jogos (sem diferenciar acento nem maiúscula) e a lista de
  resultados. Um jogo com o mesmo código de um que fica no pendrive aparece com a caixa **desligada** e o texto "Já
  está no pendrive". Em "Manter alguns", se o jogo é desmarcado à esquerda, a linha do acervo volta a poder ser
  marcada. Embaixo da lista, "Marcados: N jogos · tamanho" abre a lista dos marcados para desmarcar. A caixa de busca
  vazia mostra, apagado, "Digite aqui para buscar". O botão **Ampliar lista**, ao lado da busca, faz o acervo ocupar a
  largura toda e esconde a escolha do modo e a coluna "No pendrive", para caber mais jogos; a busca, os marcados e a
  barra de espaço continuam. **Voltar ao normal** desfaz, e sair do passo 3 também volta ao normal.
- **Embaixo, sempre à vista:** a linha "Entra … · sai … · ficam …" e a **barra de espaço** (usados, sobram). Fica
  vermelha, com o que fazer, quando não cabe.
- **Continuar** só liga quando há modo escolhido, o plano cabe e **não há problema** a resolver (os problemas aparecem
  em vermelho na própria tela, cada um dizendo o que fazer).
- **Trocar o modo depois de marcar:** os jogos marcados no acervo continuam marcados. Ao passar de "Manter alguns"
  para "Somente adicionar", todos os jogos do pendrive ficam; então um jogo marcado no acervo que já está no pendrive
  é desmarcado e a tela avisa "N jogo(s) desmarcado(s) porque já estão no pendrive."
- **Novo trabalho começa limpo:** zera os jogos marcados, a busca, as artes escolhidas à mão, o modo, o formato, as
  caixas de "fica", as pastas, os arquivos soltos e o backup. A lista do acervo já lida não é lida de novo, mas volta
  sem nenhuma marca.

### A tela Conferir e fazer

A conferência aparece em **blocos**, cada um com título em maiúsculas, a conta e o tamanho na mesma linha, e uma linha
por jogo, sem texto aninhado. Só aparecem os blocos que se aplicam, nesta ordem:

| Bloco | O que mostra |
|---|---|
| **ATENÇÃO** | Os avisos (fragmentação, nome repetido, jogo sem código), no topo. |
| **ENTRA** | Os jogos novos, com o nome que será gravado. |
| **SAI** | Os jogos que saem; em "Manter alguns", as pastas do OPL e os arquivos soltos que não ficam, e os arquivos `.elf` e `.cfg` soltos na raiz (a formatação os apaga e eles não têm caixa para manter; o `conf_apps.cfg` só aparece aqui quando a pasta `APPS` não fica); em "Somente adicionar", os arquivos soltos marcados para apagar e as cópias repetidas. Cada linha diz o motivo curto ("apagado na formatação", "cópia repetida", "marcado para apagar"). |
| **FICA** | Os jogos que ficam (recolhido quando são mais de 5), as pastas do OPL mantidas, a linha "N jogos trocam de nome" (abre "nome de hoje → nome novo") e, se houver, "N jogos continuam partidos (formato antigo)". |
| **ESPAÇO** | A mesma barra de espaço da tela Escolher (uma só barra na tela). |
| **FORMATO DO NOME** | O sistema de arquivos final, o formato, um exemplo, a versão do OPL que ele pede (exFAT pede OPL 1.2 ou mais novo; FAT32 serve em todos) e, se o sistema muda, quantos jogos passam de um formato para o outro. |
| **O QUE SERÁ FEITO** | As etapas que vão acontecer (cópia de segurança, formatar, devolver, copiar os novos, pôr as artes). Em "Somente adicionar" não há backup nem formatação. |

Depois dos blocos vem o **Backup**, só em "Manter alguns": a escolha da unidade, com a regra de não sugerir o disco do
Windows e o motivo de cada unidade que não serve, e a pasta onde o backup fica. Com a janela no tamanho mínimo, o
Backup fica abaixo da dobra e a tela rola até ele.

## Como o programa dá nome aos jogos

A regra é uma só, no Core, usada pela aba Jogos, pelo planejador, pela conferência e pela cópia. Assim o nome que
você confere em "Entra" é o que vai para o pendrive. Detalhe e motivos: `docs/nomes-dos-jogos.md`.

- **O título vem do nome do arquivo do acervo:** o programa tira o código do começo e mantém o resto, com marcas como
  "(BR)", "[Tradução]" e "Disc 1". O banco de títulos só entra quando, depois de tirar o código, o nome fica vazio ou
  vira o próprio código.
- **O nome do arquivo leva sempre o código:** `CÓDIGO.Nome.iso`, em exFAT e em FAT32 (desde a 0.14.1; antes o exFAT recebia
  `Nome.iso`, que o OPL mais novo não mostra).
- **Jogo `ul` continua `ul`** (nome do `ul.cfg`, até 32 letras sem acento), em qualquer sistema e nos dois modos. As
  artes seguem `ART\CÓDIGO_TIPO.png` nos dois formatos.
- **Correção recusada mantém o nome:** só muda de nome o jogo cuja correção foi aceita no passo 2. O jogo cuja correção foi
  recusada volta com o nome exato que tinha.
- **Passo 2:** um nome sem o código está fora do padrão, e a proposta é pôr o código na frente.

### Nome repetido

- **Mesmo nome de arquivo, código diferente** (por exemplo um arquivo do pendrive com o código de outro jogo): o jogo que
  entra recebe um nome **sugerido e editável**, com o código entre parênteses no fim (`Tekken 5 (SLUS_209.99)`), numa
  seção da tela Escolher. Enquanto os dois nomes forem iguais, **Continuar fica desligado** com o texto "Já existe
  {nome} neste pendrive. Mude o nome de um dos dois." A sugestão some sozinha quando o conflito acaba (se você
  não a editou).
- **Mesmo código** (o mesmo jogo duas vezes): só um **aviso**, que não bloqueia: "{nome} e {outro} são o mesmo jogo
  (código X). Os dois ocupam espaço e dividem as mesmas artes no OPL." Duas exceções que bloqueiam, porque dois
  arquivos não cabem no mesmo caminho: o mesmo código **e** o mesmo nome final, e duas cópias do mesmo código que
  iriam as duas para o `ul` no FAT32 ("Desmarque um dos dois").

## A ordem do trabalho e o porquê

No modo "Manter alguns", a ordem é fixa, porque perder um jogo que já estava no pendrive é o pior erro:

1. **Copiar** para o backup os jogos que ficam (ISO, ou as partes `ul` com o `ul.cfg` só dos mantidos), as artes
   deles, as pastas do OPL e os arquivos mantidos. A pasta do backup espelha o pendrive (`DVD\`, `CD\`, partes `ul`,
   `ART\`, pastas do OPL), para refazer a partir dele ficar simples. Duas coisas acompanham a pasta a que pertencem,
   mesmo ficando fora dela: com a pasta `POPS` mantida, vão também as artes dos jogos de PS1 (`ART\*.ELF_*`); com a
   pasta `APPS` mantida, vai também o `conf_apps.cfg` da raiz (a lista de apps do OPL). O espaço delas não entra na
   conta do backup (são arquivos pequenos).
   Se a cópia para aqui, o texto diz de que lado foi: **não consegui ler** o item do pendrive (arquivo faltando,
   pendrive mexido à mão, leitura que falhou) ou **não consegui gravar** na unidade do backup. Quando "Continuar" não
   resolve (o item não tem como ir para o backup), o texto manda clicar em **Descartar**, ler o pendrive de novo e
   desmarcar o item.
2. **Conferir** a cópia: o programa calcula a soma de verificação (SHA-256) do lado do pendrive durante a leitura da
   cópia e, depois, relê o arquivo do backup **sem o cache do Windows** e compara tamanho e soma. Se um jogo não
   confere, o trabalho para aí, sem formatar, e diz qual.
3. **Gravar o registro** na pasta do backup (`PS2 Kit - registro.json`). Sem ele, nada é formatado.
4. **Formatar** pelo mesmo caminho da tela Formatar, sem nenhuma exceção nova às regras dela (confirmação da tela Formatar,
   aviso de não tirar nem trocar o pendrive, pedido de administrador do Windows).
5. **Devolver** os jogos mantidos do maior para o menor, depois as pastas do OPL e os arquivos mantidos, depois os
   jogos novos, depois as artes. Cada jogo volta pela cópia segura (reserva de espaço, `.part`, conferência de
   fragmentação) e a soma é conferida enquanto o arquivo é lido.
6. **Ler de novo** o pendrive e mostrar o resultado: jogos, artes e qualquer jogo fragmentado ou que falhou.

No "Somente adicionar" as etapas 1 a 4 acima não existem: arruma, grava os novos, grava as artes e mostra o resultado.

A pasta do backup fica em `<unidade>\PS2 Kit - backups\aaaa-MM-dd HH-mm-ss <rótulo do pendrive>\` (dois-pontos não
valem em nome de pasta no Windows). A unidade de backup nunca pode ser o mesmo disco físico do pendrive do trabalho,
nem só pela letra: isso é conferido por `WindowsDiskOfPath`. Se o backup não cabe, a tela diz quanto falta.

### Continuar de onde parou

O andamento é gravado em `dados\trabalho-pendrive.json` antes de cada etapa e a cada jogo copiado. Se o programa abrir
com um trabalho pela metade, a tela avisa e oferece **Continuar**, **Ver o backup** e **Descartar**.

- Antes de continuar, confere que o pendrive é o mesmo (número de série do volume; depois da formatação, o novo
  número, que o registro guarda) e que o backup está inteiro (antes de formatar, pela soma de novo; depois de
  formatar, registro e tamanhos bastam, porque a devolução confere a soma enquanto lê).
- **Interrompido durante a formatação:** não dá para provar qual é o pendrive pelo número de série. O programa nunca
  formata sozinho: diz que o backup está guardado e conferido e oferece "Formatar de novo", que passa pela
  confirmação e pelo pedido de administrador da tela Formatar.
- Pendrive de série desconhecida nunca conta como "o mesmo pendrive" antes de formatar. Durante o trabalho também
  não: se a série esperada é conhecida e o pendrive responde sem série, o trabalho para antes de apagar ou gravar.
- **"Formatar de novo" zera o que já tinha voltado.** A formatação apaga o que a devolução anterior gravou, então a
  lista de itens concluídos (`Done`) é esvaziada ao entrar em `Formatting` e tudo volta do backup outra vez.
- No "Somente adicionar", retomar exige o mesmo número de série do início.
- **Descartar** nunca apaga o backup. Antes de formatar, o backup fica livre e entra na limpeza depois de 1 dia. A partir
  da formatação (etapa `Formatting` em diante), os jogos que estavam no pendrive podem estar só no backup: ao descartar, o programa
  marca o backup como "algo não voltou" (`HasUnrestored`) e a limpeza **nunca** o oferece. O texto de "Descartar" diz
  isso e pede para apagar a pasta à mão depois que os jogos estiverem de volta no pendrive. Descartar grava fora da
  thread da tela; se não conseguir (arquivo em uso), o trabalho continua lá e a faixa diz o que fazer.
- **Trabalho ilegível:** se o `trabalho-pendrive.json` não puder ser lido ou tiver dados em que não dá para confiar
  (ver "Os arquivos"), ele é posto de lado e a tela mostra uma **faixa de aviso fixa** com o nome do arquivo guardado
  e a pasta do backup que o trabalho ainda usava (tirada do `backups.json`; sem ela, manda procurar a pasta
  `PS2 Kit - backups`). Nada é apagado nem liberado para a limpeza. A faixa fica até o arquivo guardado ser apagado à
  mão.
- **Texto das falhas:** o trabalho nunca mostra o texto do Windows (em inglês, com o caminho inteiro). Cada falha
  ganha um motivo fixo (`IoReason`: sem espaço, arquivo em uso, protegido contra gravação, unidade desconectada,
  unidade com defeito, caminho comprido demais, ou um genérico que manda tentar de novo e olhar o registro de erros);
  o texto técnico vai para o `erros.log`. Mensagem escrita pelo próprio programa passa como está.
- Durante o trabalho, antes de cada item e de cada apagar no pendrive, o número de série é lido de novo: se outro
  pendrive foi posto na mesma letra, o trabalho para e pede o pendrive certo.

### Backups guardados e limpeza

Ao abrir o programa, se houver backups com mais de **1 dia**, uma janela lista (data, pendrive, jogos, tamanho) e deixa
marcar quais apagar; "Agora não" pergunta de novo na próxima abertura. Só entram na limpeza pastas que:

- estão dentro de `PS2 Kit - backups`, com o `PS2 Kit - registro.json` do mesmo `Id` da lista do programa;
- têm mais de 1 dia, não pertencem a nenhum trabalho (`JobId` vazio) e não têm "algo que não voltou"
  (`HasUnrestored`): um backup em que um jogo falhou na devolução nunca é oferecido, porque pode ser a única cópia;
- não são atalhos (ponto de reanálise) e não ficam fora da pasta `PS2 Kit - backups`.

Unidade desconectada: o backup não aparece até a unidade voltar, e continua na lista.

**Descartar antes do registro:** se o trabalho é descartado antes de o registro ser gravado, a pasta do backup que já
foi criada **não** tem o `PS2 Kit - registro.json`, e a limpeza só oferece pastas com ele. Essa pasta nunca aparece na
limpeza; o texto de "Descartar" cita a pasta, e ela é apagada à mão.

## Os arquivos

Todos em JSON, com os campos nomeados como no código (maiúscula inicial). Os da pasta `dados` são gravados
com arquivo temporário e renomeação, para nunca ficarem pela metade.

### `dados\configuracoes.json` (`AppSettings`, `SettingsStore`)

| Campo | O que é |
|---|---|
| `LibraryFolder` | Pasta do acervo (texto) ou `null` se não escolhida. |

Arquivo ausente ou ilegível significa configuração padrão (`LibraryFolder = null`).

### `dados\acervo.json` (`LibraryIndex`)

Índice das ISOs da pasta do acervo, para a segunda leitura ser rápida (só relê o que mudou).

| Campo | O que é |
|---|---|
| `Version` | Versão do formato (hoje `1`). |
| `LibraryFolder` | Pasta a que o índice se refere; se a pasta das Configurações mudar, o índice é refeito. |
| `Games` | Lista de entradas: `Path`, `Name`, `SizeBytes`, `ModifiedUtc`, `Code` (código do jogo ou `null`), `Media` (número: `18` = CD, `20` = DVD; ou `null`), `Problem` (texto do problema ou `null`). |

Falha passageira ao ler um arquivo (em uso, erro de leitura) não é guardada como problema permanente.

### `dados\organizacao-acervo.json` (`LibraryRenamer`)

O registro do "Desfazer a última organização". Existe um só; cada organização o substitui (só depois da primeira troca
feita), e ele é apagado quando tudo foi desfeito. Uma rodada que não renomeia nada deixa o registro como estava. Cada
troca é anotada como pendente antes de ser feita e passa para `Moves` depois.

| Campo | O que é |
|---|---|
| `Version` | Versão do formato (hoje `1`). |
| `LibraryFolder` | Pasta do acervo a que o registro se refere; de outra pasta, o Desfazer fica desligado. |
| `CreatedUtc` | Quando a organização começou. |
| `Moves` | Lista de trocas feitas, em ordem: `From` (caminho antigo) e `To` (caminho novo). |
| `Pending` | A troca que estava para ser feita quando o registro foi gravado (ou `null`). Pode ter acontecido ou não: o Desfazer confere na pasta. Registro antigo, sem este campo, é lido normalmente. |

### `dados\trabalho-pendrive.json` (`JobState`, `JobStore`)

O trabalho em andamento. Existe um só por vez; é apagado quando o trabalho termina (`Done`) ou é descartado. Arquivo
ilegível é renomeado para `trabalho-pendrive.ilegivel.json` (guardado para inspeção; um segundo vira
`trabalho-pendrive.ilegivel (2).json`, sem gravar por cima do primeiro), conta como "sem trabalho" e a tela avisa (ver
"Continuar de onde parou"). Conta como ilegível também o arquivo que abre mas não merece confiança: lista nula no
plano, `BackupFolder` que não seja filha direta de uma pasta `PS2 Kit - backups` (o trabalho grava e limpa nela), ou
arquivo do backup (`RelativePath`) com caminho absoluto ou que saia da pasta (a devolução o copia para o pendrive).

| Campo | O que é |
|---|---|
| `Id` | Identificador do trabalho. |
| `Plan` | O plano inteiro (`ClientPlan`): modo, dados do pendrive (`Stick`: `Root`, `Label`, `FileSystem`, `TotalBytes`, `FreeBytes`, `Serial`), perfil, jogos que ficam, saem e entram, pastas e arquivos mantidos, artes a completar, artes escolhidas à mão, resumo de espaço, problemas e avisos. |
| `Stage` | Etapa, como texto: `Start`, `Deleting`, `Renaming`, `BackingUp`, `BackupVerified`, `Formatting`, `Formatted`, `Restoring`, `AddingNew`, `Art`, `Checking`, `Done`. |
| `StickRoot` | Raiz do pendrive agora (muda depois de formatar ou se a letra mudar). |
| `StartedUtc` | Início do trabalho. |
| `BackupFolder`, `BackupId` | Pasta e identificador do backup deste trabalho. |
| `SerialBefore`, `SerialAfter` | Número de série do volume antes e depois de formatar. |
| `BackedUp` | Itens já copiados (e conferidos) para o backup. |
| `Done` | Chaves dos itens já concluídos nas etapas depois da formatação. |

### `dados\backups.json` (`BackupRegistry`, `BackupEntry`)

Lista dos backups que o programa fez, para a limpeza saber onde procurar. Lista ilegível é renomeada para
`backups.ilegivel.json` (nunca regravada por cima) e a lista recomeça vazia: os backups que ela citava ficam no disco
e a limpeza nunca os oferece. Lista que não abre agora (em uso) não é "lista vazia": a limpeza não oferece nada e
quem ia gravar não grava; o começo do trabalho para com um texto próprio e o fim do trabalho deixa o backup protegido.

| Campo | O que é |
|---|---|
| `Id` | Mesmo `Id` do registro dentro da pasta. |
| `Folder` | Pasta do backup. |
| `CreatedUtc` | Quando foi criado (conta o dia para a limpeza). |
| `StickLabel` | Rótulo do pendrive na época. |
| `Games`, `SizeBytes` | Jogos e tamanho; ao listar, valem os do registro da pasta. |
| `JobId` | Trabalho que ainda precisa deste backup; `null` quando nenhum. |
| `HasUnrestored` | `true` se algo que estava no pendrive não voltou e só existe neste backup; a limpeza nunca o oferece. Listas antigas, sem o campo, valem `false`. |

### `PS2 Kit - registro.json` (dentro da pasta do backup, `BackupManifest`)

A marca de que a pasta é do programa e o que ela guarda.

| Campo | O que é |
|---|---|
| `Program`, `Version` | `"PS2 Kit"` e a versão do formato. |
| `Id`, `CreatedUtc` | Iguais aos da lista `backups.json`. |
| `Stick` | Dados do pendrive na época (`Root`, `Label`, `FileSystem`, `TotalBytes`, `FreeBytes`, `Serial`). |
| `Profile` | Perfil de formatação escolhido. |
| `Items` | Itens do backup. Cada um: `Key`, `Kind` (`Game`, `Art`, `OplFolder`, `Stray`), `Title`, `Code`, `Storage`, `Media`, `UlName` e `Files` (cada arquivo com `RelativePath`, `SizeBytes`, `Sha256`). |
| `SerialAfter` | Número de série do pendrive depois de formatado, quando conhecido. |
| `JobId` | Trabalho a que o backup pertence. |

## Decisões do plano e correções da execução

As 16 decisões do plano estão no topo do plano de construção (seção "Decisões deste plano"). As que mais pesam:

- Soma de verificação SHA-256; a conferência relê o backup sem o cache do Windows.
- Espaço depois de formatar: tamanho do volume menos 64 MiB, arquivos arredondados a 32 KiB, mais a folga de 16 MiB do
  `CopyPlanner`. "Somente adicionar" usa o espaço livre de agora.
- "Nome fora do padrão" compara com o formato do sistema de arquivos do pendrive (desde 04/12/2026; antes comparava
  sempre com o nome antigo, e um pendrive todo em formato novo aparecia inteiro como fora do padrão).
- "Manter alguns" começa com todos os jogos marcados (o anti-objetivo é perder jogo).
- Perfil padrão: exFAT para PS2 exFAT, FAT32 para PS2 FAT32, outro para PS2 exFAT. O perfil PS3 não aparece.
- Jogos novos entram como na tela Jogos com "OPL antigo" desligado (`ul` só para mais de 4 GB em FAT32).
- Pasta de teste ("Usar pasta como unidade") só aceita "Somente adicionar".

Correções e aprendizados que apareceram na construção:

- Um `.zso` de nome livre agora tem o código lido de dentro do arquivo: ele entra no backup, pode ser
  renomeado como uma ISO (mantendo `.zso`) e ganha arte, em vez de ficar "sem código". Ver `docs/iso-zso.md`.
- `.zso` mantém a extensão: nunca vira `.iso` nem é partido em `ul`; um `.zso` maior que 4 GB em FAT32 é problema.
- Jogo que o programa não conseguiu devolver marca o backup como "algo não voltou" e a limpeza nunca o oferece.
- Retomada depois de formatar nunca volta atrás e nunca formata sozinha; série desconhecida nunca vale como o mesmo
  pendrive antes de formatar.
- A leitura do pendrive não quebra com nome curto na pasta `ART`; falha de arquivo em uso não vira problema
  permanente no índice; uma ISO ruim não esconde o acervo inteiro.
- Caminhos do backup só valem dentro do pendrive e a limpeza só apaga pasta realmente dentro de `PS2 Kit - backups`.
- Partes `ul` só viram finais depois da última parte; cópia `ul` pode repetir no mesmo backup.
- As outras telas só ficam travadas enquanto o trabalho do pendrive roda (não durante a leitura do passo 1); depois do
  trabalho, Jogos relê o pendrive.
- O teste de desenho das telas só grava imagens quando pedido e confere limites no tamanho mínimo da janela.

## Ajustes do teste real (04/12/2026)

Resumo do que mudou depois do teste num pendrive real de 8 GB.

- **Erro corrigido:** "Novo trabalho" guardava as escolhas antigas. Agora começa limpo (ver "A tela Escolher").
- **Jogo que já está no pendrive** não pode mais ser marcado no acervo ("Já está no pendrive").
- **Nome:** o título vem do arquivo do acervo (mantém "(BR)"), o formato segue o sistema de arquivos, a correção
  recusada mantém o nome, o jogo `ul` continua `ul`, e nome repetido tem sugestão editável ou aviso.
- **Telas:** os passos 3 e 4 viraram "Escolher"; "Conferir e fazer" ficou em blocos; a aba virou **Atualizar pendrive**;
  a aba Unidade saiu e a caixa do pendrive foi para o topo de Atualizar pendrive e de Jogos, e trava nas duas abas
  enquanto o assistente está do passo 2 ao 4.
- **Retomada:** o trabalho salvo guarda o formato do nome e o título de cada jogo novo, então uma retomada grava os
  mesmos nomes que foram conferidos. Um trabalho salvo antes dos ajustes (sem esses campos) continua funcionando, com o
  formato antigo.
- **Ícone próprio** do programa (pendrive com um controle genérico por cima, sem marca da Sony). Aparece no `.exe` e na
  janela.

### Ícone: como refazer

O desenho de origem é `src/PS2Kit.App/Assets/IconDrawing.xaml`; o `.ico` (16, 24, 32, 48 e 256 pixels, mais 64 e 128) é
`src/PS2Kit.App/Assets/ps2kit.ico` e a prévia em tamanho grande é `docs/imagens/icone-ps2kit.png`. Para refazer depois de
mudar o desenho, rodar a ferramenta `tools/IconMaker` (fora da solução; abre só o desenho, não toca em disco algum):

```
dotnet run --project tools/IconMaker -- src/PS2Kit.App/Assets/ps2kit.ico --png docs/imagens/icone-ps2kit.png
```

Nos tamanhos 16 e 24 o programa tira o que viraria mancha (os furos do conector e os analógicos). Ele os acha pela
**ordem** dos elementos no `IconDrawing.xaml`: quem reordenar o desenho precisa ajustar o `IconMaker` também.

## Jogos de PS1 (05/12/2026)

Os jogos de PS1 entram no mesmo passo **Escolher** (com a etiqueta "PS1") e rodam no PS2 pelo POPStarter.
Código: `src/PS2Kit.Core/Ps1/`.

### Como usar

1. Em **Configurações**, escolha a **pasta dos jogos de PS1** (separada da pasta dos jogos de PS2).
2. Em **Escolher**, marque os jogos de PS1 que devem entrar. Aceita `.cue` (com os `.bin`), `.ccd` (com o `.img`), `.zip` com o CUE e os BINs,
   e `.vcd` pronto. Jogo de vários discos aparece como **um jogo só**.
3. **Começar** como sempre. Os jogos de PS1 são gravados **depois** dos de PS2, no estágio "Jogos de PS1"; as artes vão
   no estágio de artes. A tela mostra "Convertendo <nome> para o PS2… 43%".
4. No resultado aparece o bloco **Para jogar os jogos de PS1** (OPL em Automático, "Artes" ligadas, os jogos ficam na
   aba Aplicativos; em exFAT, copiar `POPSTARTER` para o memory card pelo wLaunchELF; teclas para voltar ao OPL e
   trocar de disco).

O programa converte o CUE em VCD sozinho. A fragmentação do VCD é conferida **também em exFAT**; VCD fragmentado não
derruba o jogo, só entra na lista "fragmentados" com o aviso de que pode não abrir.

### `.cue` com o nome errado, `.ccd` e retomada (etapa 10, 17/12/2026)

Nada disto foi testado num PS2.

- **`.cue` que aponta para o `.bin` errado** (renomeado, ou com o caminho do computador de outra pessoa): o programa
  procura o `.bin` certo **só na pasta do `.cue`**, e só quando o **nome** prova a ligação: o nome final escrito no
  `.cue`; o `.bin` (ou `.img`) com o mesmo nome do `.cue`; ou, com várias faixas, os `.bin` com o nome do `.cue` e
  "(Track N)". Um `.bin` de outro nome nunca é usado, mesmo sendo o único da pasta (um `.cue` que sobrou de um jogo
  pegaria o `.bin` de outro). Também precisa fechar a conta (tamanhos múltiplos de 2352 e todas as faixas dentro dos
  arquivos). A linha do jogo diz qual arquivo foi usado: "O .cue aponta para um arquivo com outro nome. Usei
  "Jogo.bin", que está junto dele; o seu .cue não foi mudado." Com dúvida, nada é adivinhado e a linha ensina a
  saída: deixar o `.bin` com o mesmo nome do `.cue`. Dentro de um `.zip`, que é um jogo só, vale também a única imagem
  do pacote, se não houver outro `.cue`, `.ccd` ou outra imagem; o mesmo nome em duas pastas do `.zip` é dúvida. Uma
  imagem nunca serve a dois jogos da lista. O `.cue` nunca é alterado. A lista, a leitura do código e a gravação usam
  a mesma regra (`src/PS2Kit.Core/Ps1/CueFiles.cs`), e o `.bin`/`.cue` de jogo de PS2 também. `.cue` ou `.ccd` acima
  de 256 KB é recusado com texto próprio.
- **`.ccd` + `.img`** entram como um `.cue` + `.bin`, só com o `.img` do mesmo nome do `.ccd`. Com um `.cue` de mesmo
  nome na pasta, vale o `.cue` e aparece uma linha só (o `.img` não aparece como solto). O `.sub` não é usado: jogo
  europeu com proteção LibCrypt pode não abrir. `.ccd` sem `[TRACK]` (programa antigo), sem `.img` ou malformado tem
  texto próprio, com o que fazer. `.img` solto: "Para usar um .img de PS1, deixe junto o .ccd ou o .cue com o mesmo
  nome." `.iso` de PS1 continua recusado, com texto.
- **`.zip` trocado ou danificado depois de entrar na lista:** a gravação confere a soma (CRC) de cada arquivo e para com
  o texto que manda atualizar a lista ou baixar o jogo de novo.
- **Retomada depois de uma queda:** para cada jogo de PS1 gravado antes da queda, o programa olha os VCDs no pendrive e
  descobre de novo o código (para as artes, inclusive de jogo em `.zip`), a fragmentação e se o jogo ficou sem capa. O
  arquivo do trabalho não mudou; um trabalho que caiu numa versão antiga também é retomado assim. VCD que não dá para
  ler não para o trabalho.
- O índice guardado da pasta de PS1 passou à versão 2: na primeira vez, a pasta é lida de novo inteira.

### O que é gravado no pendrive

Por jogo (nomes só em ASCII, até 48 caracteres; o nome bonito fica só no `title=`):

| Onde | O quê |
|---|---|
| `POPS\<arquivo>.VCD` | O jogo. Escrito como `.VCD.part`, com o tamanho final reservado, e renomeado no fim. Vários discos: `D1_<nome>.VCD`, `D2_<nome>.VCD`… |
| `POPS\<arquivo>\SLOT0.VMC` e `SLOT1.VMC` | Memory cards vazios de 128 KiB (só no disco 1). Um que já existe com 128 KiB ou mais nunca é sobrescrito (pode ter jogo salvo); um menor, cortado por uma queda, é trocado por um vazio. Gravado num arquivo temporário e renomeado no fim |
| `POPS\D1_<nome>\DISCS.TXT` e `VMCDIR.TXT`, `POPS\D2_<nome>\…` | Só em jogo de vários discos, **em cada pasta de disco** (`D1_<nome>`, `D2_<nome>`, …): 4 linhas com os VCDs, e o nome da pasta do disco 1 (todos os discos usam o mesmo memory card) |
| `APPS\<nome no OPL>\XX.<arquivo>.ELF` | Cópia do `POPSTARTER.ELF`: é o atalho |
| `APPS\<nome no OPL>\title.cfg` | `title=<nome no OPL>` e `boot=XX.<arquivo>.ELF` (UTF-8 sem BOM, quebra LF) |
| `ART\XX.<arquivo>.ELF_COV.png` (e os outros tipos) | Artes, da pasta `PS1/` da base de artes. Sem código do jogo (ou sem capa na base), o resultado lista o jogo em "Jogos de PS1 sem capa" |

Uma vez por pendrive (quando entra pelo menos um jogo de PS1): `POPS\POPSTARTER.ELF` e `POPS\POPS_IOX.PAK` (só
sobrescritos se a soma for diferente) e, **só em exFAT**, `POPSTARTER\usbd.irx` e `POPSTARTER\usbhdfsd.irx` na raiz.
Esses arquivos e o `XX.<arquivo>.ELF` de cada jogo são gravados como `<nome>.part` e renomeados no fim, como os VCDs:
cancelar ou tirar o pendrive no meio não deixa um lançador cortado com o nome final.
Os quatro arquivos são baixados uma vez e guardados em `dados` (ver `docs/licencas-de-terceiros.md`).

### Regras que valem a pena saber

- Os jogos de PS1 entram nos dois modos. "Já no pendrive" olha `POPS\*.VCD`, com ou sem `D1_` (um jogo de um disco
  gravado como `D1_<nome>.VCD` conta, e o disco 1 de um jogo de vários discos gravado como `<nome>.VCD` também); em
  "Manter alguns" só conta se a pasta `POPS` for mantida.
- Espaço de cada jogo: VCDs + 256 KiB de memory cards + 167.700 bytes do ELF + 3 MB de arte; mais 1,2 MB fixos uma vez.
- O nome do jogo de PS1 não se edita na lista: vale o nome do arquivo.
- Se o POPStarter não puder ser baixado, todos os jogos de PS1 falham com a mensagem de internet, que termina com
  "Depois, faça de novo com \"Somente adicionar\"". Só quando algum jogo de PS2 foi gravado neste trabalho a mensagem
  diz também "Os jogos de PS2 já foram gravados".
- Erro ao ler a pasta de PS1: se a pasta não existe, a mensagem diz qual é e manda conectar a unidade ou escolher outra;
  qualquer outro erro mostra "Não consegui ler a pasta dos jogos de PS1…", com o que fazer.
- Retomada: `.part` sobrando é apagado e refeito; VCD completo com o tamanho certo não é refeito (chave `ps1:<caminho>`).
- Jogo de vários discos com um disco ruim: nada desse jogo entra.
- Não há escolha à mão de arte de PS1; sempre o sorteio automático.

### Lacunas pequenas conhecidas

- As duas lacunas da retomada (aviso de fragmentação e artes do `.zip`) foram fechadas na etapa 10 (ver acima).
- Sem suporte a `.7z`, `.rar`, `.chd`, `.ecm`, `.pbp`, `.bin` sem `.cue`, `PREGAP`/`POSTGAP` do CUE nem `PATCH_x.BIN`.
  O `CHEATS.TXT` de cada jogo se edita na aba Jogos (ver `docs/config-vmc-cheats.md`).
- CUE com números fora do formato (faixa fora de 01 a 99, segundo acima de 59, quadro acima de 74, mais de 99 faixas,
  número grande demais) é recusado como "CUE malformado", com a frase que manda gerar o CUE de novo.

### O que NÃO foi verificado (PS1)

Nada foi conferido num PS2.

## Painel de jogos (05/12/2026)

A aba **Jogos** mostra o que está no pendrive e deixa mexer em cada jogo sem refazer o pendrive.

- **A lista** traz os jogos de PS2 e de PS1. As colunas **Capa** e **Disco** mostram a capa e a imagem do disco; no
  PS1 a coluna Disco mostra "—". A caixa **Só sem capa** esconde os jogos que já têm capa; se todos têm, aparece
  "Todos os jogos têm capa.".
- **Detalhes:** ao escolher um jogo, aparecem a capa, o disco, o caminho no pendrive e três botões.
  - **Trocar artes...**: vale para PS2 e PS1. Cada arte tem o botão **Apagar**, que só tira a arte quando você salva;
    escolher outra imagem desfaz o Apagar. Se o jogo tem outra cópia no pendrive, a janela avisa que as artes valem
    para as duas.
  - **Renomear...**: sugere o nome da base de títulos (sem internet, sugere o nome atual). No exFAT o arquivo fica só
    com o título; no FAT32 fica `CÓDIGO.Título.iso`. Avisa o limite de 64 letras (ISO) ou 32 sem acento (jogo em
    partes). Jogo em partes: o `ul.cfg` e os pedaços mudam de nome juntos. Jogo de PS1 ainda não renomeia, e jogo sem
    código também não.
  - **Apagar...**: pede confirmação (o padrão é Cancelar) e mostra o que vai sair (até 5 itens e "e mais N
    arquivos"). Num jogo de PS2 (ISO ou `ul`) as artes só saem quando não há outra cópia do mesmo código; num jogo
    de PS1 as artes são só dele e sempre saem junto. **No PS1** a pasta `POPS\<nome>`, com o
    cartão de memória e os saves, **fica**; a pasta do `APPS` só sai inteira se tiver coisas só deste jogo (senão sai
    só o atalho); `POPSTARTER.ELF` e `POPS_IOX.PAK` ficam. Se um arquivo não puder ser apagado, o programa avisa
    (em uso, ou o Windows não deixou) e relê a lista. Se o pendrive saiu entre a pergunta e o Apagar, nada é tocado e
    o aviso pede para pôr o pendrive de volta e clicar em Atualizar. Enquanto trocar nome, apagar, baixar capas ou
    padronizar nomes trabalham, a caixa do pendrive no alto fica travada.
- **Baixar capas que faltam** (PS2 e PS1): baixa só os tipos que faltam e nunca sobrescreve. Mostra o progresso, tem
  **Cancelar** e, no fim, lista os jogos que ficaram sem capa e o motivo.
- **Padronizar nomes** (só PS2): mostra uma prévia com caixas marcadas. Sem internet não muda nada. Se um falhar,
  continua nos outros e mostra a lista dos que falharam.
- Tudo isso usa a mesma trava do pendrive que a fila e o assistente: não roda ao mesmo tempo que eles.

### Painel de jogos, parte 2 (05/12/2026)

- **Mostrar:** a caixa troca o "Só sem capa" por `Todos`, `Sem capa`, `Sem disco`, `Sem capa ou sem disco` e `Com capa`.
  Jogo de PS1 nunca entra em "Sem disco" (não tem imagem de disco no OPL).
- **Resumo embaixo da lista:** jogos e tamanho de PS2 e PS1, quantos em DVD, CD e `ul`, e o total. Conta todos os jogos do
  pendrive, não só os filtrados.
- **Exportar lista...:** salva todos os jogos do pendrive (o filtro não vale) numa planilha CSV que abre no Excel. Fica
  desligado sem jogos e enquanto outra ação mexe no pendrive. Um título que começa com `=`, `+`, `-` ou `@` ganha um
  apóstrofo na frente, para o Excel mostrá-lo como texto em vez de rodá-lo como fórmula.
- **Renomear jogo de PS1:** troca o título que o OPL mostra (`title=` do `title.cfg`); os arquivos mantêm o nome.
- **Conferir cópia...** (no painel de detalhes; desligado para PS1 e sem jogo escolhido): lê o jogo do pendrive e calcula
  o MD5, mostra o progresso e depois compara com o mesmo jogo do acervo (mesmo código e tamanho, pela pasta do acervo
  das Configurações). A janela diz uma de quatro coisas: "A cópia no pendrive é idêntica à do acervo.", "...é
  diferente da do acervo. Apague o jogo do pendrive e copie de novo.", "Não achei este jogo no acervo para comparar."
  ou "Conferência cancelada.". O MD5 do pendrive aparece sempre que a leitura terminou, com o botão **Copiar MD5**. O
  botão da janela é **Cancelar** enquanto lê (para a leitura e a janela fica, dizendo que cancelou) e vira **Fechar**
  depois; fechar a janela no meio também para. Jogo em partes (`ul`) é lido parte por parte, como um arquivo só; se
  falta parte, a janela diz para copiar o jogo de novo e não mostra MD5.
- **Limpar sobras...** (junto de Padronizar nomes): lê o pendrive de novo na hora (nunca usa a lista da tela, para uma
  leitura que falhou não fazer toda arte parecer sobra) e mostra as artes, configurações (CFG), cheats (CHT) e cartões
  de memória (VMC e cartões de PS1) de jogos que não estão mais lá. Cada linha tem caixa; artes, configurações e cheats
  vêm marcados, **cartões de memória vêm desmarcados** e levam o aviso "pode ter jogos salvos". Embaixo, o total
  marcado. "Apagar marcados" ainda pergunta uma vez (Cancelar é o padrão; a pergunta cita os cartões se algum estiver
  marcado). Pendrive tirado no meio: nada é apagado e o aviso pede para pô-lo de volta. Falhas vão para um relatório
  (até 15 e "e mais N"); no fim a lista é relida. Apagar é definitivo (não vai para a Lixeira).

## Decisões que ainda podem ser revistas

Decisões tomadas durante a construção, registradas para quem for mexer nesta tela:

1. **Duas cópias `ul` do mesmo jogo que JÁ ESTÃO no pendrive** são só um aviso, sem escolha de qual fica (a ideia
   inicial era escolher). O `ul.cfg` não distingue as duas e remover pelo código tira as duas; apagar uma é à mão. Isto
   não vale para dois jogos que estão ENTRANDO agora com o mesmo código e os dois indo para o `ul` no FAT32: esse caso
   bloqueia o Continuar ("Desmarque um dos dois"), porque o `ul.cfg` não aceita o mesmo código duas vezes (ver "Nome
   repetido").
2. **Conferir e fazer sem as caixas "Vão ficar também"** das pastas do OPL: as pastas são escolhidas no
   passo 3 (Escolher).
3. **Marcas do acervo somem quando a pasta do acervo muda** (jogos marcados no passo 3 não valem para outra pasta).
4. **Outras telas travam só enquanto o trabalho do pendrive roda**, não durante a leitura do passo 1.
5. **"Descartar" depois de formatar**: o backup é marcado como "algo não voltou" e a
   limpeza nunca o oferece; a pasta é apagada à mão quando os jogos estiverem de volta no pendrive.
6. O tratamento da falta de espaço, do nome fora do padrão e dos arquivos estranhos, e o "Manter alguns" começar todo marcado.

## O que NÃO foi verificado

- **Nenhum pendrive real** foi usado: todos os testes usam pastas como pendrive e como unidade de backup, e um dublê
  que esvazia a pasta no lugar da formatação.
- `WindowsVolumeReader` e `WindowsDiskOfPath` (que leem o volume e o disco físico) nunca rodaram contra unidades
  reais; só foram testados com dublês. É o `WindowsDiskOfPath` que faz o backup recusar o próprio pendrive.
- **Os ajustes de 04/12/2026 não foram testados num pendrive real** (nem o formato novo do nome, nem a caixa do pendrive
  com unidade de verdade, nem o ícone na barra de tarefas) e **nada foi conferido num PS2**: nem jogo inteiro devolvido,
  nem jogo em `ul`, nem arte.
- Texto de motivo do passo 2 para NTFS: o programa só examina pendrive FAT32 ou exFAT, então o texto "FAT32" aparecer
  para NTFS não deveria acontecer na prática.
- A janela real de limpeza (`BackupCleanupDialog.ShowDialog`) e a abertura do Explorer ("Ver o backup") nunca rodaram;
  os testes usam dublês de `IDialogService`.
- Formatação real, UAC real e retomada no meio da formatação num disco de verdade não foram exercitados.

## Conferir as cópias do acervo (19/12/2026)

Em **Configurações**, o botão **Conferir as cópias…** lê cada ISO da pasta de jogos e calcula o MD5. Depois compara com
a lista do PlayStation 2 do Redump que a pessoa baixou no site e escolheu (o programa não baixa a lista: o `robots.txt` do
Redump pede que robôs não baixem; ver a avaliação interna do projeto). A lista é a mesma do "Conferir cópia"
da aba Jogos, guardada em `dados\redump\ps2.dat`.

- **Só lê.** Os resultados ficam em `dados\conferencia-acervo.json`, nunca na pasta do acervo. Cada jogo é guardado assim
  que termina de ser lido; Cancelar e fechar o programa não perdem o que já foi lido.
- **Segunda vez:** um jogo com o mesmo caminho, tamanho e data não é lido de novo. A comparação com a lista é feita na
  hora de mostrar, então trocar a lista não exige ler os jogos de novo.
- **Resultado:** quantos são iguais a uma cópia conhecida, os nomes dos diferentes (normal em tradução ou mod; num jogo
  que deveria ser original, pode ser cópia com defeito) e quantos são de CD, que a lista guarda em outro formato e não dá
  para comparar.
- **Na lista do Atualizar pendrive:** cada jogo de PS2 conferido mostra "Cópia igual à do disco original" ou, em
  amarelo, "Cópia diferente…".
- Enquanto lê, organizar nomes, converter ZSO e trocar a pasta esperam. As outras telas continuam livres.
- **Falta:** conferir um acervo de verdade inteiro (a leitura das listas reais já foi conferida, ver abaixo). Jogos de CD
  de PS2.

### Listas baixadas do libretro, PS1 e Super Nintendo (19/12/2026)

O dono do projeto perguntou se a lista não podia ficar guardada em algum lugar, para ninguém precisar baixar à mão. O projeto
libretro (do RetroArch) mantém no GitHub uma cópia das listas do Redump e do No-Intro, em formato texto "clrmamepro",
com licença CC BY-SA 4.0. O `robots.txt` do Redump vale para o site deles, não para o GitHub. A avaliação ficou registrada nas notas internas do projeto.

- **Onde:** `RomListKind` (em `Redump/RedumpList.cs`) tem as três listas: `ps2.dat` e `ps1.dat` (Redump) e `snes.dat`
  (No-Intro), todas em `dados\redump`. O endereço é o arquivo "raw" do repositório `libretro/libretro-database`.
- **Quando baixa:** só quando a pessoa diz Sim na pergunta "Baixar a lista agora?" ou clica em **Baixar a lista**. Não
  escolhe outro arquivo. A lista é lida inteira antes de ser guardada (`.part` trocado só depois), então um download
  ruim nunca troca uma lista boa.
- **Leitura:** `RedumpList.Read` reconhece sozinho o XML do site do Redump e o texto do libretro. Cada lista só aceita o
  próprio console ("Sony - PlayStation" não passa por "PlayStation 2", e vice-versa).
- **Uma lista para o programa todo:** `RomLists` (no App) é uma só, usada pelas Configurações, pela janela Conferir cópia
  e pela seção Super Nintendo. Ela lê de novo só quando o arquivo muda, o que resolveu o "Conferir cópia" que via a lista
  velha até abrir o programa de novo.
- **PS1:** a lista do Redump guarda, para cada disco, só a faixa de dados (Track 01, ou o `.bin` único). O programa lê o
  `.cue` e calcula o MD5 do primeiro arquivo quando ele tem só a faixa 1. Um disco em `.zip`, `.vcd`, `.ccd` ou com todas
  as faixas num arquivo só fica de fora. Um jogo de vários discos só aparece como "igual" quando todos os discos
  comparáveis batem; um disco diferente basta para "diferente".
- **Super Nintendo:** o programa já calculava o CRC-32 de cada ROM sem o cabeçalho de copiadora, que é como o No-Intro
  guarda. Conferir é instantâneo e não lê as ROMs de novo. Com uma lista guardada, a pasta já abre marcada.
- **Crédito:** na tela Sobre ("Listas dos discos e cartuchos originais") e no texto da pergunta.
- **Conferido com as listas reais** (baixadas em 19/12/2026, versão 2026.11.14, num programa de teste fora do projeto):
  PS2 com 11.110 discos, PS1 com 10.102 e Super Nintendo com 3.742 cartuchos, cada uma lida em menos de 0,2 s. Cada lista
  recusou ser lida como a de outro console. Na pasta `D:\Jogos SNES` do dono, quase todas as ROMs saíram iguais ao
  original. As "diferentes" foram as de amostra, protótipo ou marcadas `[b]`. Nada disso foi gravado no programa nem no
  repositório.
- **Teste no programa (19/12/2026, build Debug, internet de verdade):**
  - **Super Nintendo**, pasta `D:\Jogos SNES` (2.105 `.sfc` entre quase 13 mil arquivos, com subpastas): "Conferir com a
    lista…" fez a pergunta, o Sim baixou a lista em poucos segundos e a coluna Situação se encheu. Resumo: "Das 2103 ROMs,
    2056 são iguais a um cartucho original (lista do No-Intro). 47 são diferentes…".
  - **Erro achado e corrigido:** com milhares de ROMs a aba Apps travava por vários segundos a cada giro da roda do mouse.
    A lista de ROMs não tinha rolagem própria, então crescia com as linhas e desenhava todas de uma vez. Agora ela tem
    altura máxima (420) e rolagem própria, e desenha só as linhas à vista (a roda passa para a página quando a lista chega
    ao fim). Teste novo em `LayoutTests`. Ler a pasta inteira leva cerca de 1 minuto.
  - **PS2**, Configurações > "Conferir as cópias…" com a pasta de jogos (110 jogos): o Sim baixou a lista e a leitura
    começou ("Conferindo 3 de 110…, falta cerca de 36 min"). Cancelar no jogo 9 mostrou o relatório parcial (8 lidos, 6
    iguais, 1 diferente, 1 CD sem comparação) e o aviso de que o lido fica guardado. Pedir de novo recomeçou em "1 de
    102", sem perguntar pela lista outra vez. Fim, em cerca de 35 min: 110 jogos, 33 iguais ao disco original, 72
    diferentes (quase todos com "BR" ou "Dublado" no nome, ou seja, traduções) e 5 CDs sem comparação.
  - **Janela Conferir cópia** (aba Jogos, com a pasta de teste `demo-facebook`, só leitura), sem lista guardada: o botão
    **Baixar a lista** baixou e já mostrou "Lista de 2026.11.14, com 11.110 discos", trocando o botão de escolher por
    "Trocar a lista…". Os jogos dessa pasta são de mentira (2 MB), então o programa os trata como CD ("não dá para
    comparar"): é a regra do tamanho, certa para jogos de verdade.
  - **Atualizar pendrive**, passo 3: cada jogo do acervo mostra "Cópia igual à do disco original (Redump)" ou "Cópia
    diferente…". **Segundo erro achado e corrigido:** a lista do acervo rolava para o lado, então a frase longa do
    "diferente" (e nomes longos) não quebrava linha e saía cortada na borda. Agora a lista não rola para o lado e o texto
    quebra. Teste novo em `LayoutTests`.
  - **PS1:** não há jogo de PS1 em `.cue`/`.bin` neste PC (só `.VCD`, que não se comparam), então a conferência de PS1
    ficou só nos testes automáticos.
