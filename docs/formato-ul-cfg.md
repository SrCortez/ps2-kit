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
    avisa e **não** mostra "Apagar sobras…"; `DeleteOrphanParts` também se recusa. No Verificar pendrive é **Problema**.
  - `ul.cfg` com outros jogos: aviso com "Apagar sobras…"; a pergunta diz os códigos e que pode ser um jogo completo.
  - Artes, CFG e CHT desses códigos não contam como sobra em "Limpar sobras…" (corrigido na 0.12.1).
  - No Atualizar pendrive com "Manter alguns", essas partes já vêm marcadas para guardar (`StrayEntry.MaybeGame`).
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

## Fontes

- Open PS2 Loader: `include/supportbase.h` (registro), `src/system.c` (`USBA_crc32`), `src/supportbase.c` (nome das partes) — https://github.com/ps2homebrew/Open-PS2-Loader, conferido em 01/12/2026.
- Conferência cruzada do CRC: libopl (Nold360).

## Pendente

A fixture de `ul.cfg` gerada por **ferramenta independente de verdade** (USBUtil ou OPL Manager em pendrive real) ainda não existe. O teste `Crc_matches_usbutil_reference` está com `Skip` até ela chegar (`tests/PS2Kit.Core.Tests/Ul/Fixtures/`). Os vetores acima vêm de um port independente, não da ferramenta que o usuário usaria; por isso o modo `ul` **não deve ser chamado de pronto** antes de testar num PS2 real com OPL antigo.
