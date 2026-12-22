# Correções prontas para jogos de PS1 (Etapa 16)

> **Escondida até o teste num PS2.** Nada desta página foi conferido num PS2. O botão só aparece na compilação Debug ou no
> programa publicado aberto com `--correcoes-ps1` (`PendingFeatures.Ps1Fixes`). Desligada, não há botão, comando nem atalho
> que chegue à janela; uma pasta de pacote guardada antes fica nas Configurações, sem uso.

Desenho: documento interno do projeto
(os desvios ficam no fim dele). Formato dos arquivos do POPStarter: [formato-cheats-popstarter.md](formato-cheats-popstarter.md).

## Para que serve

Alguns jogos de PS1 só rodam direito no POPStarter com arquivos de correção (`PATCH_n.BIN`, `TROJAN_n.BIN`) e linhas no
`CHEATS.TXT` da pasta do jogo. Há pacotes prontos com esses arquivos na internet. O PS2 Kit **não traz nem baixa** pacote
nenhum: a pessoa baixa um em que confia, escolhe a pasta dele, e o programa acha a correção do jogo e copia para o pendrive.

## O que a pessoa vê

Na aba **Jogos**, com **um** jogo de PS1 do pendrive escolhido, o botão **Correções prontas…** fica ao lado de
**Configurar…**. A janela tem:

1. **Pasta do pacote:** o caminho e **Escolher pasta…**. A pasta fica guardada nas Configurações (`Ps1FixesFolder`) só para
   lembrar; o programa **nunca grava nada nela**.
2. **Correções para este jogo:** uma linha por pasta do pacote que serve, com o nome, como foi achada ("pelo código do jogo"
   ou "pelo nome, confira") e os arquivos. Uma escolha só. Vem marcada sozinha só quando há **uma** achada pelo código.
3. **Mostrar todas as correções do pacote**, com busca pelo nome da pasta, para quem não achou. Pasta que não pode ser
   aplicada aparece com o motivo.
4. **O que vai mudar:** arquivos que entram, arquivos que saem da frente (e voltam ao desfazer), linhas que entram no
   `CHEATS.TXT`, troca do modo de som, e as pastas de todos os discos.
5. Avisos em amarelo, quando valem (região diferente, código repetido no pacote, achada pelo nome, correções que mudam a
   velocidade, troca de uma correção por outra).
6. **Aplicar** (com **Cancelar** enquanto copia) · **Desfazer correção** (só quando há uma correção posta pelo PS2 Kit) ·
   **Fechar**.

Em cima, sempre: "Pode não resolver, e pode piorar: teste no PS2. Dá para desfazer." Logo abaixo, a situação do jogo:
se há correção posta pelo programa, qual, e se há arquivos de correção postos à mão. Quando nada é achado, a janela aponta
para **Configurar…**, onde ficam os modos de compatibilidade.

Na biblioteca de rede o botão fica desligado, como tudo de PS1 (`TargetAction.Ps1`).

## Como o jogo é achado

- **Código do disco** (o mesmo que o programa já lê do `.VCD`). A região vem do começo do código: `SLUS`/`SCUS` EUA,
  `SLES`/`SCES` Europa, `SLPS`/`SLPM`/`SCPS` Japão.
- Ordem: (a) código escrito no nome da pasta ou de um arquivo dela (`SCUS-94426`, `SCUS_944.26`, `SCUS94426`);
  (b) a **tabela nossa** `src/PS2Kit.Core/Ps1/correcoes-ps1.json`; (c) o nome, só para pasta que não tem código escrito
  no nome (a tabela não tem todos os relançamentos de um jogo). Pasta que cita uma versão do disco (`[v1.0]`) nunca vem
  marcada: a pessoa confere e escolhe.
- O nome é comparado sem acento, pontuação, artigos e o que está entre parênteses e colchetes; romano e arábico valem o
  mesmo. Números contam: "Tekken" não acha "Tekken 3".
- Pasta de outra região não é sugerida; aparece em "Mostrar todas", com aviso. `[All versions]` serve a todas.

### A tabela

Arquivo JSON embutido no programa. Só tem nomes de pasta e códigos, nada do pacote:

```json
{ "versao": 1, "correcoes": [ { "pasta": "Jogo\\Jogo (USA)", "codigos": ["SLUS_000.00"] } ] }
```

- `pasta` é o caminho relativo dentro do pacote, com `\`, comparado pelo fim do caminho e sem diferença de maiúsculas.
- Código só entra depois de conferido em fonte. Entrada mal escrita é ignorada sozinha; as outras continuam valendo.
- Vai vazia nesta etapa: o mantenedor preenche depois da conferência com o pacote real.

## O que é lido no pacote

- A pasta escolhida pode ser a raiz do pacote, uma pasta de cima ou a de um jogo só. Até 6 níveis e 10.000 itens; atalhos
  e pastas de sistema são pulados. Passou do limite: a janela pede uma pasta mais específica.
- Só contam `PATCH_[0-9].BIN` e `TROJAN_[0-9].BIN` (sem diferença de maiúsculas) que comecem com o próprio nome e número e
  tenham de 16 bytes a 4 MB. Pasta com um desses reprovado, ou com dois arquivos de mesmo nome que só mudam nas
  maiúsculas, não pode ser aplicada.
- `CHEATS.TXT`: o da própria pasta ou, se não houver, o da pasta de cima mais próxima dentro do mesmo jogo no pacote. Um
  `.TXT` com "CHEATS" e uma região no nome só vale para jogo dessa região. Dois que servem: nenhum é usado, com aviso.
- `.xdelta` e `.ppf` nunca são usados: mudam a imagem do jogo. Pasta que só tem isso aparece desligada, com o motivo.

## O que é gravado no pendrive

Só na pasta de cada disco, `POPS\<nome do VCD>\` (vários discos: todas, e a janela diz quais).

- `PATCH_n`/`TROJAN_n` que já estão lá saem da frente, mesmo com outro número: viram `<nome>.antes-da-correcao`. Se já
  existir um com esse nome e sem registro nosso, nada é feito e a janela explica.
- `CHEATS.TXT`: edição no lugar, com o código da Etapa 10. Entram só as linhas com `$` do pacote que faltam; o resto do
  arquivo fica byte a byte, na mesma codificação. Dois modos de som não combinam: entra o do pacote, e a janela mostra a troca.
  Sem arquivo, é criado só com as linhas que valem.
- Cada arquivo entra por `.part`, é relido e comparado com o do pacote antes de ganhar o nome final. O espaço livre é
  conferido antes. O pacote e o pendrive são lidos de novo na hora de aplicar: mudou desde a prévia, nada é feito.
- **Registro** `correcao-ps2kit.json` na pasta de cada disco, escrito **antes** da primeira mudança: nome da correção,
  data, SHA-256 do que entrou, o que saiu da frente e o `CHEATS.TXT` antigo e o novo. Sem caminho do computador.
- Falha ou cancelamento no meio: tudo volta. O que não voltar é dito pelo nome.
- Trocar uma correção por outra: a primeira é desfeita antes.
- O save (`.VMC`) e a imagem (`.VCD`) nunca são lidos, mudados nem copiados por esta função.

## Desfazer

- Só apaga arquivo cujo SHA-256 ainda é o que o programa gravou, e devolve os `.antes-da-correcao`. Arquivo mudado
  depois fica, e é dito.
- `CHEATS.TXT` volta ao antigo só se ainda for igual ao que o programa gravou; se a pessoa mexeu depois, fica, e é dito.
- O registro é dado de fora: só vale com nomes dos padrões aceitos, sem caminho, e com até 1 MB. Registro estragado: o
  programa não mexe na pasta e pede para arrumar à mão.
- Se o programa fechar no meio de uma gravação, o registro já está lá: **Desfazer correção** devolve o que foi mudado.

## Onde está no código

| Parte | Arquivo |
| --- | --- |
| Nomes, região, códigos no nome, chave do título | `src/PS2Kit.Core/Ps1/Ps1FixNames.cs` |
| Tabela nossa | `src/PS2Kit.Core/Ps1/Ps1FixTable.cs`, `correcoes-ps1.json` |
| Leitura do pacote (só leitura) | `src/PS2Kit.Core/Ps1/Ps1FixPack.cs` |
| Achar o jogo | `src/PS2Kit.Core/Ps1/Ps1FixMatcher.cs` |
| Plano (o que vai mudar) | `src/PS2Kit.Core/Ps1/Ps1FixPlan.cs` |
| Registro | `src/PS2Kit.Core/Ps1/Ps1FixRecord.cs` |
| Aplicar e desfazer | `src/PS2Kit.Core/Ps1/Ps1FixStore.cs` |
| Janela | `src/PS2Kit.App/ViewModels/Ps1FixesViewModel.cs`, `Views/Ps1FixesDialog.xaml` |
| Botão e trava do pendrive | `src/PS2Kit.App/ViewModels/GamesViewModel.Ps1Fixes.cs` |

Testes: `tests/PS2Kit.Core.Tests/Ps1/Ps1Fix*Tests.cs` (pacotes de mentira feitos pelo próprio teste em pasta temporária,
falha e cancelamento em cada passo com um e vários discos, aplicar e desfazer comparando a árvore inteira byte a byte) e
`tests/PS2Kit.App.Tests/Ps1FixesTests.cs`.

## Falta

- Conferência de leitura com o pacote real do mantenedor (fora dos testes): quantas pastas servem, quantas não, e por quê.
- Preencher a tabela, com códigos conferidos.
- Teste num PS2, começando pelo Street Fighter Alpha 3 (USA). Só depois disso a função sai do esconderijo.

## De onde veio a tabela (17/12/2026)

- 165 pastas do pacote de 11/08/2023, 358 pares pasta → código. Só nomes de pasta e códigos; nada do pacote.
- Códigos lidos em páginas públicas: listas do psxdatacenter.com (EUA, Europa, Japão) e fichas do psxpaldb.com; alguns
  estão no nome da pasta ou no `CHEATS.TXT` do próprio pacote. Cerca de metade tem duas fontes, o resto uma só.
- Ficaram de fora, de propósito: relançamentos com código próprio (Best, Greatest Hits de outro número), discos de
  brinde, coletâneas em que a fonte não diz qual disco é qual jogo (Final Fantasy IV, V e Chrono Trigger dos EUA e da
  Europa) e uma pasta sem fonte (Thrasher, Japão). Esses jogos ainda são achados pelo nome, com o aviso de conferir.
- Um código errado na tabela faria a correção vir marcada para o jogo errado. Por isso a janela sempre mostra a pasta e os
  arquivos antes de gravar, e quem achar um erro deve avisar.
- Conferência com o pacote real (só leitura): 227 pastas lidas, 203 podem ser aplicadas, 24 recusadas por só terem
  `.xdelta`/`.ppf`. Dos 358 códigos, 326 chegam numa pasta só; os outros têm mais de uma versão ou variante, e a pessoa escolhe.
  As "correções gerais" do pacote aparecem só em "Mostrar todas", sem sugestão.
