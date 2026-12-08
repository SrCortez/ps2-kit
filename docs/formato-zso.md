# Formato ZSO e comportamento do OPL — verificado no código-fonte

Fontes lidas por `gh api` em 2026-12-05:
- `ps2homebrew/Open-PS2-Loader` master (HEAD b3a21997, 2026-10-13): `modules/isofs/zso.c`, `modules/isofs/zso.h`,
  `modules/isofs/lz4.c`, `modules/isofs/isofs.c`, `modules/iopcore/cdvdman/cdvdman.c`, `device-bdm.c`,
  `src/supportbase.c`, `src/bdmsupport.c`, `src/hddsupport.c`, `src/zso.c`, `include/supportbase.h`, `pc/ziso.py`, `README.md`.
- `unknownbrackets/maxcso` (HEAD 961f232c, 2024-01-26): `README_ZSO.md`, `src/cso.h`, `src/output.cpp`, `src/sector.cpp`,
  `src/sector.h`, `src/compress.cpp`, `cli/cli.cpp`.
- `lz4/lz4` `doc/lz4_Block_format.md`.

Convenção: "OPL" = Open-PS2-Loader master; linhas são do arquivo como está na master acima (podem deslocar com o tempo).

---

## 1. Cabeçalho ZSO (24 bytes, little endian)

Definição do OPL (`modules/isofs/zso.h`, struct `ZISO_header`) e do maxcso (`src/cso.h`, struct `CSOHeader`, `#pragma pack(1)`):

| Offset | Tipo | Campo | Valor escrito por maxcso / ziso.py | O que o OPL faz com ele |
|---|---|---|---|---|
| 0 | u32 | magic | bytes `5A 49 53 4F` = "ZISO" (`ZSO_MAGIC 0x4F53495A`) | **Único campo validado** (ProbeZSO / ProbeZISO comparam só o magic) |
| 4 | u32 | header_size | 0x18 (24) | Não lido. Mas o índice é lido em `lsn*4 + sizeof(ZISO_header)` = **24 fixo** (`zso.c:59`) |
| 8 | u64 | total_bytes (tamanho do ISO descompactado) | tamanho do ISO | Usado: `ziso_total_block = total_bytes >> 11` (`zso.c:24-26`, só 32 bits baixos + 11 bits altos) |
| 16 | u32 | block_size | 2048 (maxcso padrão <2 GiB), ziso.py 2048 | **IGNORADO**. O leitor é fixo em 2048 (comentário em `zso.c:42`: "made to work with 2048 block size") |
| 20 | u8 | version | 1 (maxcso ZSO: `header->version = fmt_==CSO2 ? 2 : 1`; ziso.py `ver=1`) | Ignorado pelo OPL (ziso.py descompressor rejeita `ver > 1`) |
| 21 | u8 | align (= index_shift no maxcso) | 0..n | Usado: `ziso_align = header->align` (`zso.c:22`) |
| 22 | u8[2] | reservado | 0 | Ignorado |

Prova de que o OPL só olha o magic (`src/supportbase.c` ProbeZISO, ~l.477-492):
```c
if (read(fd, &ziso_data, sizeof(ziso_data)) == sizeof(ziso_data) && ziso_data.header.magic == ZSO_MAGIC) {
    ziso_init(&ziso_data.header, ziso_data.first_block);
```
(`first_block` é só o 1º word do índice e `ziso_init` nem o usa.) Tamanho do struct em C: 4+4+8+4+1+1+2 = 24.

README_ZSO.md do maxcso confirma a lista: magic "ZISO", header_size sempre 0x18, uncompressed_size, block_size "normalmente 2048", version "sempre 1", index_shift, unused[2]=0.

## 2. Índice

- Logo após o cabeçalho, em offset 24: `ceil(total_bytes / block_size) + 1` entradas u32 LE (maxcso `output.cpp` `WriteCSOIndex`: `(sectors + 1) * sizeof(uint32_t)`; ziso.py: `total_block + 1`). Para ISO de PS2 (múltiplo de 2048): `blocos = total_bytes / 2048`, entradas = `blocos + 1`.
- Cada entrada: bit 31 = bloco **sem compressão** (cru); bits 0-30 = posição do bloco no arquivo `>> align`.
  - Posição real em bytes = `(entrada & 0x7FFFFFFF) << align`.
  - maxcso: `CSO_INDEX_UNCOMPRESSED = 0x80000000`, `index_[s] = dstPos >> indexShift_; if (ORIG) index_[s] |= 0x80000000` (`output.cpp` UpdateIndex ~l.298-302). ziso.py: `index_buf[block] |= 0x80000000  # Mark as plain`.
- Tamanho em disco do bloco i = `((idx[i+1] & 0x7FFFFFFF) - (idx[i] & 0x7FFFFFFF)) << align` — **inclui o preenchimento (padding) até o próximo bloco** (`zso.c:81`: `b_size = (b_size - b_offset) << ziso_align`). O OPL então usa `MIN(b_size, 2048)` como número de bytes a copiar (`zso.c:84`). Não há campo de tamanho separado; por isso as posições têm que ser **estritamente crescentes** (README_ZSO: "index entries must be incrementing; reordering or deduplication not supported").
- Regra da última entrada: `idx[blocos]` = posição de fim dos dados do último bloco (`write_pos >> align`), normalmente == tamanho do arquivo (maxcso `output.cpp` ~l.248-249: `index_[s] = dstPos >> indexShift_`; ziso.py: `index_buf[block] = write_pos >> align`). O OPL usa essa entrada final como `o_end` quando lê o último bloco (`zso.c:64`), sem tratamento especial além disso. Bit 31 da última entrada: o OPL mascara com `& 0x7FFFFFFF`, então deve ficar 0.
- Entre o fim do índice e o 1º bloco: maxcso faz `Align(dstPos_)` logo no início (`output.cpp:87`); ou seja o 1º bloco também começa em múltiplo de `1<<align`. ziso.py faz `set_align` antes de cada bloco (inclusive o 1º).
- Leitura do índice no OPL: janela de `ZISO_IDX_MAX_ENTRIES = 257` entradas (1028 bytes) a partir de `lsn*4 + 24` (`zso.c:58-60`); lê além do fim do índice perto do fim do arquivo (lê dados, inofensivo desde que o arquivo tenha esses bytes/cluster).

## 3. Compressão

- **LZ4 "raw block", sem moldura (frame)**. Prova: OPL chama `LZ4_decompress_fast((char*)ziso_tmp_buf, (char*)addr, 2048)` (`zso.c:89`) — API de bloco, sem cabeçalho de frame/magic `04 22 4D 18`, sem tamanho. maxcso: `LZ4_compress_HC(...)` e `LZ4_compress_default(...)` (`sector.cpp:268,279`) — saída de bloco crua. ziso.py: `lz4.block.compress(..., store_size=False)`.
- O decodificador do OPL é o LZ4 antigo embutido (`modules/isofs/lz4.c`, "LZ4_VERSION_MINOR 1") em modo **"fast" (sem checar tamanho da entrada)** e *withPrefix* em GCC. Comportamento exigido, lido em `lz4.c` ~l.400-480:
  1. **Descomprime exatamente 2048 bytes**; a sequência final tem que ser só literais terminando em `oend` (`if ((!endOnInput) && (cpy != oend)) goto _output_error`).
  2. Usa cópia "wild" (escreve até 8 bytes além) — depende das regras de fim de bloco do LZ4: `cpy > oend - LASTLITERALS → erro "last 5 bytes must be literals"`. Compressores LZ4 normais (lz4/lz4hc, K4os, etc.) já respeitam.
  3. Bytes depois do fim lógico do bloco (padding) são **ignorados** (não conhece o tamanho de entrada). Padding pode ser qualquer byte (README_ZSO: NUL recomendado; ziso.py usa 'X' por padrão).
  4. Bloco de LZ4 "sem moldura", sem prefixo de tamanho de 4 bytes (não usar `LZ4_compress` com cabeçalho de tamanho).
- **Tamanho de bloco aceito pelo OPL: somente 2048.** Não existe código que leia `block_size`; o índice é indexado direto pelo LSN (`ziso_idx_cache[cur_block - start]` com `cur_block = lsn`, `zso.c:47,63`) e cada bloco descomprime 2048 bytes. Um ZSO com block_size 4096/16384 daria leitura errada (não é rejeitado, só corrompe/falha).
- ziso.py aceita `-b` múltiplo de 2048 (`bsize % 2048 != 0` erro), mas o OPL só entende 2048; o padrão do script é `DEFAULT_BLOCK_SIZE = 0x800`.
- **maxcso, padrões para ZSO:**
  - Bloco padrão: `SMALL_BLOCK_SIZE = 2048`, mas **`LARGE_BLOCK_SIZE = 16384` quando a entrada é >= 2 GiB e `--block` não é dado** (`compress.cpp` ~l.17-20 e l.169-171: `size >= LARGE_BLOCK_SIZE_THRESH (0x80000000)` → `blockSize_ = 16384`). **ARMADILHA:** um DVD >= 2 GiB comprimido com `maxcso --format=zso` sem `--block=2048` sai ilegível pelo OPL. Tem que passar `--block=2048`.
  - Alinhamento (index shift) automático pelo pior caso (todos os blocos crus): `worstSize = dstPos_ + srcSize`; para i de 62 a 31, se `worstSize >= 1<<i` então `indexShift_ = i + 1 - 31` (`output.cpp` ~l.56-72). Resultado: < 2 GiB → 0; [2 GiB, 4 GiB) → 1; [4 GiB, 8 GiB) → 2; etc. `indexAlign_ = 1 << indexShift_`; cada bloco é alinhado com zeros (`Align()`, `static char padding[2048] = {0}`).
  - Quais algoritmos no modo ZSO (`cli.cpp` ~l.328-329): desliga zlib/7zip/zopfli/libdeflate/lz4brute; **fica LZ4 HC (níveis 16 só, `level = allowBrute ? 4 : 16`, loop `level <= 16; level += 3`) + LZ4 default**.
  - Quando grava o bloco **sem compressão**: `Sector::FinalizeBest` (`sector.cpp:139-150`): se `AlignedBestSize(align) >= blockSize_` (tamanho comprimido arredondado ao alinhamento não é MENOR que o bloco) → descarta o comprimido e grava cru (`bestFmt_ = SECTOR_FMT_ORIG`, bit 31 ligado). Antes disso `SubmitTrial` só aceita o comprimido se `size + origMaxCost_ < bestSize_` (padrão `orig-cost = 0` → estritamente menor que 2048). Ou seja: **comprimido só se (tamanho + padding de alinhamento) < 2048**.
  - Blocos crus ocupam exatamente `block_size` bytes; o último bloco é completado com zeros se o ISO não for múltiplo (`output.cpp` ~l.158-170).
- **ziso.py (referência do OPL):** `COMPRESS_THREHOLD = 95` → bloco cru se `100*len(zso)/len(plain) >= 95`; align = `total_bytes // 2**31` **calculado sobre o tamanho descomprimido** (a opção `-a` é sobrescrita pela linha `align = total_bytes // 2 ** 31`); se mesmo assim o índice passar de 2^31, aborta com "Align error". Nível `-c 1` = lz4 default, `>1` = lz4 HC com `compression=level` (README do OPL sugere `-c 2`).

### Regras do LZ4 block (lz4_Block_format.md) que o codificador precisa seguir
- Sequência = token (1 byte) + [bytes extras do tamanho do literal] + literais + offset (u16 LE) + [bytes extras do match length]. Token: nibble alto = tamanho dos literais (15 → soma bytes seguintes até um < 255), nibble baixo = tamanho do match - 4 (15 → idem).
- `minmatch` = 4. Offset 1..65535 (0 inválido); offset conta para trás a partir da posição de saída atual; match pode ser maior que o offset (sobreposição, cópia byte a byte).
- Fim do bloco: (1) a última sequência só tem literais, sem offset (nibble baixo do token = 0); (2) **os últimos 5 bytes da entrada são sempre literais**; (3) **o último match tem que começar pelo menos 12 bytes antes do fim** (blocos < 12 bytes não comprimem; independentes < 13 também não).
- Para blocos independentes de 2048 bytes: não referenciar nada antes do início do bloco (o decoder do OPL em GCC não rejeita `ref < dest` — usa *withPrefix* —, então um offset errado leria lixo).
- Recomendação prática: usar uma biblioteca LZ4 (p.ex. `K4os.Compression.LZ4`, `LZ4Codec.Encode`/HC) em modo bloco independente e conferir que o resultado cabe com margem; não escrever codificador próprio.

## 4. Comportamento do OPL

### Versões
- `v1.1.0` (release de 2021-09-09): **sem ZSO**. Verificado: `modules/isofs/zso.c` não existe na tag (HTTP 404) e `src/supportbase.c` na tag tem 0 ocorrências de "zso".
- Primeiro commit do ZSO: `c34a072b` "Added ZSO code, sector cache, and ZISO compressor." em 2022-05-08 (histórico de `modules/isofs/zso.c`; depois refeito/ajustado em 2022-07-19/20, 2023-08, e 2024-04-01 "Fix OoB checks in ZSO + Updated Python ZSO script (#1209)").
- Releases no GitHub hoje: `v1.1.0` e a pré-release rolante `latest` (2026-12-03). **Não existe tag v1.2.0** (404). O README diz "As of version 1.2.0, compressed ISO files in ZSO format are supported" — na prática ZSO existe só nas builds `latest`/beta (1.2.0-beta), nunca em release estável 1.1.0 ou anterior. exFAT USB "since OPL v1.2.0 beta - rev1880", fragmentação parcial até 64 fragmentos "rev1893".
- Anotação: "ZSO só 1.2.0-beta/latest" é o que o código e o README sustentam; não achei a numeração exata do primeiro beta que traz ZSO (não verificado).

### Dispositivos
O leitor ZSO é genérico no módulo `cdvdman` (`ProbeZSO` em `cdvdman.c:241-253`, chamado antes da primeira leitura; troca `DeviceReadSectorsPtr` por `DeviceReadSectorsCompressed`) e roda sobre `DeviceReadSectors` do dispositivo:
- **BDM (USB, MX4SIO, iLink, etc.)** e **SMB**: arquivo `.zso` dentro de `CD/` ou `DVD/`. Suportado (README l.73: "PS2 games in ISO and ZSO formats", pastas CD/DVD para USB e SMB). `bdmsupport.c`/`ethsupport.c` ajustam `settings->common.zso_cache`.
- **HDD (APA, expansion bay)**: não é arquivo; a imagem fica crua no início da partição do jogo (offset `OPL_HDD_MODE_PS2LOGO_OFFSET`); `hddsupport.c:592-606` detecta `*(u32*)IOBuffer == ZSO_MAGIC` e usa `ziso_total_block`. README: "To install onto expansion port HDD, you can use the latest version of HDL-Dump." (fora do escopo de uma ferramenta de pendrive).

### Nome de arquivo
`isValidIsoName` (`supportbase.c:62-77`): aceita nome terminado em `.iso` **ou `.zso`** (strcasecmp, sem diferenciar caixa), mesma regra para os dois:
- Formato antigo (`GAME_FORMAT_OLD_ISO`): `SLUS_123.45.Nome do Jogo.zso` — tamanho >= 17 com `name[4]=='_'`, `name[8]=='.'`, `name[11]=='.'`. Funciona igual para .zso (a verificação é só do sufixo). Esse formato dispensa abrir a imagem para ler o código (startup lido do nome; "old iso format can't be cached").
- Formato novo (`GAME_FORMAT_ISO`): `Qualquer Nome.zso` (size >= 5). OPL **monta a imagem** (`fileXioMount("iso:", fullpath, FIO_MT_RDONLY)` e lê `iso:/SYSTEM.CNF;1`, `scanForISO`, `supportbase.c:~335-350`) — `isofs.irx` entende ZSO (`ProbeISO9660` chama `ProbeZISO` e troca `cdEmuRead` para `cdEmuReadCompressed`, `isofs.c:508-535`). Se não conseguir ler SYSTEM.CNF, o jogo é **silenciosamente ignorado** na lista.
- Limite do nome: `NameLen > ISO_GAME_NAME_MAX (160)` → ignorado; `ISO_GAME_EXTENSION_MAX 4` (".zso"); `GAME_STARTUP_MAX 12` (`include/supportbase.h`).
- Detalhe de caixa: a lista aceita `.ZSO` maiúsculo, mas `sbPopulateConfig` só marca o formato "ZSO" no config se a extensão for exatamente `.zso` (`strcmp`, `supportbase.c:817-820`). Recomenda-se gravar sempre `.zso` minúsculo.
- O caminho do arquivo é remontado com `game->extension` (`sbCreatePath`, l.725-732), então a extensão gravada é a do disco.

### FAT32 / exFAT / 4 GB
- FAT32 limita arquivo a 4 GiB-1; para ISO/ZSO o OPL **não tem formato dividido** (`scanForISO` define `game->parts = 1`); a divisão em partes é só o formato **UL (ul.cfg / USBExtreme)**. README l.78 e l.116: DVD >4 GB só se o sistema de arquivos aceitar arquivos grandes; em FAT32 "games larger than 4GB must use USBExtreme format".
- Logo, um ZSO que passe de 4 GiB-1 não cabe em FAT32; em exFAT cabe (suportado desde 1.2.0-beta rev1880 segundo o README).
- **UL + ZSO: não suportado.** Entradas do ul.cfg não têm extensão (`g->extension[0] = '\0'`, `GAME_FORMAT_USBLD`) e a sondagem da camada 1 (`sbGetISO9660MaxLBA`/`sbProbeISO9660`) usa `ProbeZISO` no arquivo da *parte* escolhida (`layer1_part`), não no espaço contínuo; nenhuma ferramenta gera isso. Não testei empiricamente — conclusão por leitura de código.
- Índice vs. 4 GB: posição = `(entrada & 0x7FFFFFFF) << align`; sem alinhamento só cabem 2 GiB (31 bits). Com `align = 1`: 4 GiB; `align = 2`: 8 GiB. Em `read_raw_data` (`cdvdman.c:~189`): `lba = offset / (2048 >> shift)` e `pos = (offset << shift) & 2047` — valores de `align` até 11 funcionam (>11 divide por zero).

### Fragmentação
- BDM: o arquivo é lido por lista de fragmentos (`USBMASS_IOCTL_GET_FRAGLIST`); `BDM_MAX_FRAGS = 64` fragmentos (compartilhados com o VMC); mais que isso → erro `_STR_ERR_FRAGMENTED` (`bdmsupport.c:~445-455`). Vale igual para .zso e .iso. README: arquivos devem estar "ideally defragmented", parcial até 64 fragmentos. SMB não tem esse limite (lê por rede).
- Leitura a partir do dispositivo é feita em setores de 2048 (`read_raw_data` lê setor inteiro e copia o trecho; no BDM por `bd_defrag` com `lsn*4` setores de 512). O OPL lê sempre o setor de 2048 que contém o fim do último bloco — por segurança, o tamanho final do arquivo deveria ser múltiplo de 2048 (**recomendação minha; não verifiquei se um arquivo cujo tamanho não é múltiplo de 2048 falha de fato** — maxcso/ziso.py não preenchem o fim e funcionam na prática).

## 5. CD vs DVD

**Só pela pasta.** `sbReadList` chama `scanForISO(path, SCECdPS2CD, ...)` para `<prefixo>CD` e `scanForISO(path, SCECdPS2DVD, ...)` para `<prefixo>DVD`; `game->media = type` (`supportbase.c:~388-393, ~357`). O OPL não inspeciona o disco para decidir mídia. `sbProbeISO9660` só é executada se `game->media == SCECdPS2DVD` (DVD pode ter 2 camadas) e lê o setor de `layer1_offset` via `ziso_read_sector` quando é ZSO. Código de dual-layer: `layer1_start = *(u32*)(setor16 + 80)` (volume space size do PVD, lido do setor 16 já descomprimido; `sbGetISO9660MaxLBA`). CD → pasta CD; DVD5/DVD9 → pasta DVD. Colocar na pasta errada muda `settings->media`/leitura de camada (no CD ou DVD errado, jogos com leitura de mídia podem falhar — não testado).

Também: `mediaLsnCount` = `ziso_total_block` para ZSO (`sbGetMediaLsnCount`, `supportbase.c:~520-535`), então o tamanho no cabeçalho (`total_bytes`) tem que ser o do ISO original exato (usado para emulação de leitura fora do fim da mídia).

## 6. O que uma ferramenta precisa respeitar para o OPL ler o ZSO

1. Magic "ZISO", header 24 bytes, `header_size = 24`, `version = 1`, reservado 0.
2. `block_size = 2048` (OPL assume 2048; nunca 16384, nem se `maxcso` escolher sozinho).
3. `total_bytes` = tamanho exato do ISO (múltiplo de 2048).
4. Índice com `total_bytes/2048 + 1` entradas, crescente, última = fim dos dados `>> align`, bit 31 só nos blocos crus.
5. `align` mínimo tal que `(tamanho_final_do_arquivo >> align) < 2^31`: 0 até < 2 GiB, 1 até < 4 GiB, 2 até < 8 GiB. Para destino FAT32 (<4 GiB), `align` ≤ 1. Cálculo seguro: usar o pior caso (cabeçalho + índice + todos os blocos crus), como o maxcso; ou 2 passadas.
6. Cada bloco começa em múltiplo de `1 << align`; preencher o intervalo com zeros. O tamanho "lógico" que o OPL lê = delta do índice (inclui padding).
7. **Guardar bloco comprimido só se `tamanho_comprimido_arredondado_ao_alinhamento < 2048`**; caso contrário gravar os 2048 bytes crus com bit 31 ligado. Isso também protege o buffer in-place: o OPL lê os dados compactados no FIM do buffer de saída (`c_buff = addr + count*2048 - compressed_size`, `zso.c:69`), o que exige que a soma dos deltas de qualquer sequência de `count` blocos seja ≤ `count*2048` (senão `c_buff` fica antes de `addr` — corrupção de memória do IOP).
8. LZ4 raw block independente por bloco, com as regras de fim de bloco; saída exata de 2048 bytes quando descomprimida.
9. Extensão `.zso` minúscula; dentro de `CD/` ou `DVD/` conforme a mídia; nome `SLUS_123.45.Nome.zso` (formato antigo, sem montar a imagem) ou nome livre (OPL monta e lê SYSTEM.CNF); nome sem extensão ≤ 160 chars. Arquivo único, ≤ 4 GiB-1 em FAT32; contíguo ou ≤ 64 fragmentos no BDM.
10. Ler código do jogo de dentro de um .zso (para o nome antigo): ler o índice, descomprimir blocos até achar o PVD (setor 16: `CD001`), pegar `rootDirtocLBA`/`size` em `PVD+0x9C` (diretório raiz: LBA em +2 u32 LE, tamanho em +10 u32 LE), descomprimir o diretório raiz, achar a entrada `SYSTEM.CNF;1`, ler seu extent e procurar `BOOT2 = cdrom0:\SLUS_123.45;1`. O OPL faz o mesmo via ISO9660 em `isofs.c` (`ProbeISO9660`: `maxLBA = *(u32*)&buf[0x50]`, `rootDirtocLBA = tocEntry->fileLBA` com tocEntry em `buf+0x9c`). (`GetStartupExecName`, `supportbase.c:~79-120`, tira `cdrom0:\` e corta em `;`.)

## Itens NÃO verificados / ressalvas
- Não encontrei tag de release estável com ZSO; a numeração do primeiro beta com ZSO não foi confirmada.
- Comportamento real de arquivo ZSO com tamanho final não múltiplo de 2048 (recomendo preencher com zeros até 2048; não afeta o índice se o último delta não for alterado — cuidado: a última entrada do índice deve continuar apontando para o fim dos dados reais, o preenchimento fica depois).
- ZSO em UL, exFAT em hardware real, e jogos DVD em pasta CD (ou vice-versa): só leitura de código/README, não testado.
- Não rodei o OPL nem o descompressor LZ4; as regras de LZ4 vêm do `lz4.c` embutido e do documento oficial.

## Decisão do PS2 Kit sobre o LZ4

A pesquisa acima sugere uma biblioteca LZ4. O projeto só adota biblioteca de terceiro com cartão no
registro interno de avaliação de dependências, e não há cartão de LZ4. Por isso o PS2 Kit tem codificador e decodificador LZ4 próprios
(formato de bloco público). Para não depender de o codificador estar certo, todo bloco comprimido é descomprimido por
um decodificador estrito e comparado com o original antes de ir para o arquivo; se não bater, o bloco vai cru.