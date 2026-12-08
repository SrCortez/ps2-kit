# FAT32 gravado pelo programa

Versões do Windows podem recusar formatar FAT32 acima de 32 GB. Na nossa medição, o build 26300 formatou 64 GB,
mas não dá para contar com isso em todo PC. Além disso, o
FAT32 precisa existir antes da tabela ([formatacao.md](formatacao.md)). Por isso, em disco com setor de 512 bytes, quem grava é
sempre o `Fat32Writer`, em qualquer tamanho (ver `FormatPlan.UseOwnFat32`). No exFAT ele grava só um FAT32 provisório.

## Origem e licença

Tradução para C# da parte FAT32 de `f_mkfs` e `f_setlabel` da **FatFs** (ChaN), licença permissiva de uma condição:
manter o aviso no código-fonte. O aviso está no topo de `Fat32Layout.cs` e `Fat32Writer.cs` e em
[licencas-de-terceiros.md](licencas-de-terceiros.md).

Única fonte usada: a FatFs do espelho `abbrev/fatfs`, commit `ab992fcf2926b8a1ee3f0a8f9cefb6584174100d` (`ff.c`,
`ff.h`, `ffconf.h`, `diskio.h` e a licença). A especificação da Microsoft e programas GPL (Rufus, fat32format,
dosfstools) não foram consultados. SHA-256 de cada arquivo em `tools/fatfs-referencia/LEIA-ME.txt`.

## Parâmetros

| O que | Valor |
|---|---|
| Setor | 512 bytes (disco de 4 KB é recusado no `FormatPlan`) |
| Tipo na FatFs | `FM_FAT32 \| FM_SFD`, `n_fat = 2`, `align` = setores por cluster |
| Início da partição | setor 2048, gravado no `HiddSec` |
| Reservados | 32 + o que faltar para a área de dados começar num múltiplo do cluster |
| Setores de cada FAT | `(setores / setores por cluster × 4 + 8 + 511) / 512` |
| Raiz | cluster 2, um cluster, com a entrada do nome (`PS2` ou `PS3`) |
| FSInfo / cópia do boot / cópia do FSInfo | setores 1, 6 e 7 |
| Nome no setor de boot | `NO NAME`, como a FatFs deixa; o nome de verdade é a entrada na raiz |
| Número de série | vem de quem chama (a FatFs tira da data e do tamanho) |

O alinhamento só é igual ao da FatFs se a partição começar num múltiplo do cluster. 2048 serve para todos os tamanhos
até 64 KB; outro início que não sirva é recusado antes de gravar.

`Compute` recusa onde a FatFs recusa, inclusive o caso em que a `f_mkfs` aceita mas a própria FatFs não monta depois
(FAT de 0x200000 setores ou mais).

Nome aceito: A-Z, 0-9, espaço e `_`, até 11 caracteres. É mais estreito que a FatFs, que também passa minúscula para
maiúscula. Nome em branco não cria a entrada, igual a ela.

## O que mudamos

1. **Ordem.** A FatFs grava o setor de boot no começo. Nós zeramos o setor 0 e a cópia (setor 6) e descarregamos; depois
   o resto dos reservados, as duas FATs e a raiz; depois as cabeças das FATs, os dois FSInfo, o nome e a cópia do boot;
   descarregamos; e só então o setor 0, com outra descarga. Interrompido no meio, o pendrive não parece bom.
2. **Reservados zerados.** A FatFs só grava os setores 0, 1, 6 e 7 da área reservada; num pendrive usado sobraria dado
   antigo nos outros. Nós zeramos todos. Por isso a comparação é com a FatFs rodando num arquivo todo em zero.
3. **Todo resultado conferido.** A `f_mkfs` ignora o retorno do `disk_write` em três gravações: a cópia do setor de boot
   (setor 6), a cópia do FSInfo (setor 7) e o FSInfo (setor 1). A `sync_fs` também ignora ao regravar o FSInfo. No
   nosso código qualquer falha vira exceção.
4. **Cancelar ou falhar.** Se o pedido de cancelar chegou antes da primeira gravação, nada é tocado. Depois dela,
   cancelar ou falhar deixa o setor 0 zerado: o sistema de arquivos antigo já foi descartado e é preciso formatar de
   novo. Se a falha for na última gravação, o programa tenta zerar o setor 0 outra vez. Se o pendrive parou de
   responder, não há o que garantir.
5. **Descarga a cada 32 MiB** enquanto zera, para o progresso mostrar o que já chegou ao pendrive e o cancelamento
   responder logo.

## Para quem chama (Task 5)

- Quem chama hoje é o `TableWriter`, com um `PartitionStream` sobre a alça do disco, antes de a tabela existir.
- O `Stream` começa no primeiro setor da partição. Toda gravação começa em múltiplo de 512 e tem múltiplo de 512 bytes.
- `FILE_FLAG_NO_BUFFERING` exige também **memória** alinhada ao setor, e um vetor comum do .NET não garante isso. Não
  usar essa opção sem copiar para um buffer alinhado.
- `FileStream` com `bufferSize` 0. Para `FileStream` a descarga é `Flush(true)`; qualquer outro `Stream` tem que chegar
  ao aparelho no `Flush()`.

## Como foi conferido

- `tools/fatfs-referencia` compila a FatFs original e gera as fixtures. Os testes comparam, byte a byte, do setor 0 até o
  fim da raiz em arquivo esparso: 33, 64, 128, 1024 e 2047 GiB com 32 KB; 257 MiB com 4 KB; 58591 MiB com 64 KB.
- 1024 e 2047 GiB gravam cerca de 0,8 GB de zeros na pasta temporária e só rodam a pedido. No PowerShell:
  `$env:PS2KIT_TESTES_GRANDES = '1'; dotnet test --filter Big_structures; Remove-Item Env:PS2KIT_TESTES_GRANDES`
- 568 tamanhos (limites e sorteados com semente fixa) em que a conta, ou a recusa, tem que ser igual à da FatFs.
- Um leitor pequeno no projeto de testes, sem código em comum, refaz início dos dados e clusters a partir dos bytes.
- Partições de 257, 600, 1100 e 2050 MiB, com os clusters que o plano escolhe (4, 8, 16 e 32 KB), lidas de volta por esse leitor;
  e todo disco de 259 a 4200 MiB, de 1 em 1 MiB, tem conta aceita.
- Falha e cancelamento em cada operação, num "pendrive" de memória cheio de 0xFF.
- O 7-Zip, quando instalado, abre a imagem de 33 GiB como FAT32.
- Em VHD, em 02/12/2026: nos 7 testes de
  FAT32 que passaram, o Windows montou o volume e o `chkdsk` deu código 0. O oitavo, 10 vezes seguidas em 64 GiB, parou na
  rodada 2 por recusa na trava inicial, antes de apagar, e não chegou ao `chkdsk`.
- Em VHD, em 03/12/2026, 11:18: todos os testes de
  FAT32 passaram, inclusive 10 vezes seguidas em 64 GiB, e nenhum `chkdsk` deu código diferente de 0.

## O que NÃO foi conferido

- Pendrive ou HD de verdade, inclusive a gravação pela alça do disco antes da tabela (em VHD ela rodou).
- Leitura num PS2 (OPL, wLaunchELF) e num PS3.
- Cluster de 32 KB num PS2 de verdade.
