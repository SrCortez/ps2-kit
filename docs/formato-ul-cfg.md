# Formato `ul.cfg` (OPL antigo em FAT32)

O `ul.cfg` fica na raiz do pendrive e lista os jogos que foram **partidos em pedaços de 1 GiB**, para caber no limite de 4 GiB por arquivo do FAT32. Implementação: `src/PS2Kit.Core/Ul/`.

## Registro (64 bytes)

O arquivo é uma sequência de registros de 64 bytes, sem cabeçalho.

| Offset | Tamanho | Conteúdo |
|---|---|---|
| 0 | 32 | Nome do jogo, ASCII, preenchido com `00` (não precisa de `00` final) |
| 32 | 3 | `"ul."` |
| 35 | 12 | Código do jogo (`SLUS_203.12`), preenchido com `00` |
| 47 | 1 | Número de partes |
| 48 | 1 | Mídia: `0x12` CD, `0x14` DVD |
| 49 | 4 | Zeros |
| 53 | 1 | `0x08` (valor fixo) |
| 54 | 10 | Zeros |

O nome tem no máximo 32 bytes e só ASCII (`GameFileName.ForUl` garante isso). `UlEntry` recusa nome maior ou com caractere fora do ASCII.

## Nome das partes

`ul.%08X.<código>.%02x`, com o CRC em hexadecimal **maiúsculo** (8 dígitos) e o número da parte (a partir de 0) em hexadecimal **minúsculo** (2 dígitos). Exemplo: `ul.30C76171.SLUS_203.12.0a` é a parte 10 de "Final Fantasy X". Cada parte tem 1 073 741 824 bytes; só a última pode ser menor. Um jogo de tamanho múltiplo exato de 1 GiB não ganha parte vazia.

## CRC (`USBA_crc32`)

**Não** é o CRC-32 padrão. É a função `USBA_crc32` do OPL (`src/system.c`), calculada sobre o nome do registro. Pontos que precisam ser reproduzidos como estão:

1. Todas as variáveis são `int` de 32 bits **com sinal** (o teste `crc < 0` e o deslocamento aritmético importam).
2. A tabela é preenchida de trás para frente: `crctab[255 - table] = crc`, polinômio `0x04C11DB7`, 8 passos por entrada.
3. `crc` e `count` **não** são reiniciados depois do laço da tabela: o `crc` começa com o valor que sobrou da última entrada e o `count` começa em 0.
4. O laço principal consome também o `\0` final da string e para quando lê o `\0` ou quando `count > 32`:
   `crc = crctab[byte ^ ((crc >> 24) & 0xFF)] ^ ((crc << 8) & 0xFFFFFF00)`.

Vetores conferidos contra uma implementação independente (Python, libopl de Nold360), em 01/12/2026:

| Nome | CRC |
|---|---|
| `Final Fantasy X` | `30C76171` |
| `Pro Evolution Soccer 6` | `C72F931D` |
| `God of War II` | `BA7BEEF8` |
| `A` | `935FAD90` |
| `ABCDEFGHIJKLMNOPQRSTUVWXYZ012345` (32 caracteres) | `E221E678` |

## Regras de gravação

- `ul.cfg` é gravado em `ul.cfg.tmp` e depois movido por cima (troca atômica). Se já houver registro com o mesmo código, ele é substituído.
- **Todas as partes ficam como `.part` até a última estar gravada** (`ul.30C76171.SLUS_203.12.00.part`, `….01.part`…).
  Só depois da última é que todas são renomeadas para o nome final, e só depois disso o registro entra no `ul.cfg`.
  Assim, se o programa for morto ou o pendrive arrancado durante a gravação, sobram apenas arquivos `.part`, que a
  próxima leitura do pendrive apaga (só os nomes que o PS2 Kit grava; veja abaixo).
- Cada parte tem o tamanho inteiro reservado antes de ser gravada (`SetLength`, como a cópia de ISO), para o sistema de
  arquivos escolher um trecho contíguo: é o modo em que o OPL antigo exige a parte num pedaço só.
- Cancelamento ou erro no meio: apagam-se os `.part` e as partes já renomeadas por aquela execução, e o `ul.cfg` não é tocado.
- Partes fora da lista ("partes órfãs", `ScanResult.OrphanUlParts`): partes com nome final cujo código não tem registro no
  `ul.cfg`. Podem ser um **jogo inteiro** que perdeu o registro ou o que ficou se o programa morreu **entre renomear as
  partes e gravar o `ul.cfg`**; nada no pendrive diz qual dos dois. A gravação em partes do mesmo código é recusada.
  - `ul.cfg` ausente, vazio ou sem nenhum registro legível (`UlCfgFile.IsListLost`, `ScanResult.UlListLost`): a tela Jogos
    avisa, mostra só **"Recuperar jogos…"** (não mostra "Apagar sobras…") e `DeleteOrphanParts` também se recusa. No
    Verificar pendrive é **Problema**, e o texto manda para Corrigir ou "Recuperar jogos", nunca para apagar.
  - `ul.cfg` com outros jogos: aviso com **"Recuperar jogos…"** antes de "Apagar sobras…". Desde a revisão de 17/12/2026,
    **"Apagar sobras…" nunca apaga um jogo inteiro** (`UlCfgFile.PlanOrphanDelete`, achado de nova na hora de apagar): cada
    conjunto fora da lista passa pelo `UlSetInspector`; inteiro fica, disco que não deu para ler fica (falha de leitura e
    disco que não é jogo dão o mesmo resultado), e só o que não fecha um jogo (parte faltando, tamanho errado, falta o fim)
    é apagado. A pergunta conta só o que vai sair e diz quais códigos ficam; se nada sai, só um recado manda para
    "Recuperar jogos". Antes, a cópia apagava todas as partes fora da lista, e o Verificar mandava usar "Apagar sobras…"
    para partes incompletas de um código, o que levava junto um jogo inteiro de outro código.
  - Com um conserto parado no meio (estado `gravando`), nada é apagado nem recuperado: o aviso da tela Jogos, a gravação
    em partes do mesmo código e o "Voltar para ISO" mandam usar "Devolver o ul.cfg antigo…" antes.
  - Artes, CFG e CHT desses códigos não contam como sobra em "Limpar sobras…" (corrigido na 0.12.1).
  - No Atualizar pendrive com "Manter alguns", essas partes e a pasta `PS2KIT` já vêm marcadas para guardar
    (`StrayEntry.KeepByDefault`). Com um conserto parado no meio, o Atualizar pendrive não começa (veja
    `docs/atualizar-pendrive.md`).
- Limpeza de `.part` na leitura do pendrive: só nomes exatos do PS2 Kit — `ul.XXXXXXXX.<código>.nn.part` na raiz,
  `*.iso.part` em `DVD`/`CD` e `<código>_<TIPO>.png|jpg.part` em `ART`. Outros `.part` (de downloads de quem usa o pendrive, por
  exemplo) ficam.
- Registro cujo código não é um código de jogo canônico (`SLUS_203.12`) é ignorado na leitura (o código vira nome de
  arquivo), mas continua intacto no `ul.cfg` ao regravar.
- Remover um jogo tira o registro do `ul.cfg` primeiro e depois apaga as partes (CRC do nome guardado + código).
- Juntar (`JoinAsync`) escreve `<iso>.part` e renomeia no fim; faltando uma parte, avisa qual.
- Se já existe parte com o mesmo nome no pendrive, a gravação recusa (o jogo precisa ser removido antes).
- `ul.cfg` em uso por outro programa (não dá para ler): o jogo aparece com o problema "O ul.cfg do pendrive está em
  uso por outro programa…" em vez de um erro genérico.

## Conserto da lista (Etapa 3, ainda sem versão)

Desenho: documento interno do projeto. Código em `src/PS2Kit.Core/Ul/`.

- **Ler as partes** (`UlPartScanner`, só leitura): todo arquivo da raiz que casa com `ul.XXXXXXXX.CÓDIGO.nn` (expressão de
  `UlCfgFile.TryParsePartName`), agrupado por soma do nome **e** código.
- **Conferir um conjunto** (`UlSetInspector`): numeração de 0 sem buraco, todas as partes com 1 GiB menos a última (1 byte
  a 1 GiB), no máximo 255, e o disco lido pelas partes (`UlPartsStream` + ISO9660, nunca UDF) com `SYSTEM.CNF`. O **tamanho
  declarado no disco** (volume da ISO9660) pega o caso de faltar só a última parte, quando a numeração parece completa: se o
  disco é maior que a soma e a última parte tem 1 GiB exato, o conjunto é recusado ("Falta o fim do jogo"). Com a última
  parte menor, é aceito (pode ser ISO cortada). DVD de duas camadas não declara a segunda camada, então o disco não
  denuncia a falta das últimas partes: por isso um **registro** que diz ter mais partes do que há, com a última inteira,
  fica travado como "Falta a parte N" e a contagem nunca é baixada.
- **Descobrir o nome** (`UlNameFinder`): a soma do nome está no nome das partes. Testa os nomes já conhecidos (registros
  do `ul.cfg` e das cópias guardadas), as variações do título da base e as do código. Sem acerto, sugere o título da base
  (ou o código) e as partes são renomeadas para esse nome. **Suposição:** a soma e o corte em 32 bytes vêm do código do
  OPL; nunca foram comparados com um `ul.cfg` do USBUtil (veja "Pendente").
- **Simular** (`UlRepair.Examine` + `Preview`, não grava): cada registro e cada conjunto solto vira uma linha — entra
  (`Add`), acerta o nome (`MatchName`), corrige quantidade ou mídia (`FixRecord`), sai sem partes, repetido ou estragado
  (`Drop*`) ou travada com o motivo (`None`). Registros que não mudam saem **byte a byte** iguais, inclusive nome acentuado
  gravado por outro programa. Registro com duas ou mais cópias soltas do código e nome que não confere com nenhuma fica
  travado dizendo isso (não é "sem partes"), e nenhuma das cópias entra. Duas cópias soltas sem registro: entra uma, e a
  outra diz que há outra cópia **fora da lista** que entra no lugar dela, com o nome dos arquivos a apagar para trocar.
  Nome com símbolo sem forma ASCII (ex.: `★`) fica com dois espaços seguidos (`GameFileName.ForUl`): não juntamos, porque
  a soma mudaria para os jogos já gravados assim e o programa passaria a pedir para renomeá-los. A caixa de nome já mostra a forma gravada (sem
  símbolos, sem espaço nas pontas): o que se vê é o que vai para a lista.
- **Gravar** (`UlRepair.Apply`): examina de novo e compara com a simulação (mesmos bytes do `ul.cfg`, mesmos nomes e
  tamanhos das partes); a simulação confere que nenhum nome novo existe, e a renomeação nunca sobrescreve; cria `PS2KIT\ul\AAAAMMDD-HHMMSS\` no pendrive com a cópia do
  `ul.cfg` (relida e comparada) e `conserto.json` (estado `gravando`, SHA-256 do antigo e do novo, trocas de nome com o
  tamanho de cada parte); renomeia as partes sem sobrescrever; grava o `ul.cfg` novo (`.tmp`, troca e releitura); estado
  `pronto`. Falha no meio desfaz na hora, conferindo no disco cada troca do registro (não só as que deram certo), e só diz
  "Tudo voltou a ser como era" depois de conferir; se nem isso der, o texto manda usar "Devolver o ul.cfg antigo…".
- **Devolver** (`UlRepairUndo`): vale qualquer conserto parado no meio (o mais novo deles, mesmo que haja um pronto
  depois); sem nenhum, o mais novo pronto. Pasta com `conserto.json` estragado é pulada, não esconde as de antes. O
  `ul.cfg` de agora tem de ser o que o conserto gravou ou ainda o antigo; cada troca de nome é conferida antes de mexer em
  qualquer arquivo. Conserto parado no meio sempre tem saída, com todas as partes de cada jogo sob um nome só: com o
  `ul.cfg` ausente (a troca foi cortada), o antigo volta e o `ul.cfg.tmp` do conserto (conferido pelo SHA-256) sai; com o
  `ul.cfg` mudado depois, o `ul.cfg` fica como está e as partes voltam ao nome antigo, menos as que **só** a lista de agora
  usa (a cópia antiga não usava): para essas o conserto é terminado (as que faltam ganham o nome novo). Assim o acerto de
  nome, em que a lista antiga já apontava para o nome novo, volta ao nome antigo sem recusa. A única recusa é parte com os
  dois nomes ou sem nenhum, e o texto diz para **não** apagar a pasta do conserto. Coberto por
  `UlRepairStopTests` (acerto de nome, entrada com nome novo e troca de código × parada após cada renome e após gravar o
  `ul.cfg` × lista igual, mudada ou ausente). O `conserto.json` vem do pendrive: só é confiado se
  todo nome nele passa pela expressão das partes, sem pasta e sem nome repetido; ele e as cópias do `ul.cfg` são lidos só
  até 1 MiB. As cópias nunca são apagadas pelo programa (menos de 10 KB cada).
- **Voltar para ISO** (`UlToIso`, também por `StickConverter`): acha o registro por código **e** nome (dois registros do
  código → recusa), confere o conjunto, grava `DVD\` ou `CD\CÓDIGO.Nome.iso.part` com MD5 do que sai das partes, relê,
  compara e renomeia. Só então tira **aquele** registro do `ul.cfg` e apaga **aquelas** partes. Cancelar ou falhar antes
  disso apaga o `.part` e deixa tudo como estava. O MD5 garante que a ISO é igual às partes, não que as partes estavam boas.

## Fontes

- Open PS2 Loader: `include/supportbase.h` (registro), `src/system.c` (`USBA_crc32`), `src/supportbase.c` (nome das partes) — https://github.com/ps2homebrew/Open-PS2-Loader, conferido em 01/12/2026.
- Conferência cruzada do CRC: libopl (Nold360).

## Pendente

A fixture de `ul.cfg` gerada por **ferramenta independente de verdade** (USBUtil ou OPL Manager em pendrive real) ainda não existe. O teste `Crc_matches_usbutil_reference` está com `Skip` até ela chegar (`tests/PS2Kit.Core.Tests/Ul/Fixtures/`). Os vetores acima vêm de um port independente, não da ferramenta que o usuário usaria; por isso o modo `ul` **não deve ser chamado de pronto** antes de testar num PS2 real com OPL antigo.
