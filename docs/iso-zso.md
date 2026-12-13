# ISO, ZSO, disco e BIN/CUE

O formato do ZSO, conferido no código
do OPL, está em `docs/formato-zso.md`.

## O que é ZSO

É a ISO comprimida, bloco a bloco (2048 bytes por bloco, compressão LZ4). Um jogo costuma ficar de 10% a 40% menor, e
o PS2 lê direto do pendrive: não precisa descomprimir antes.

**Quando usar:** pendrive pequeno, ou jogo grande demais para o espaço que sobra. Jogos que já vêm comprimidos
(vídeos, música) quase não encolhem; o programa grava esses blocos como estão.

## Como usar

Aba **Jogos**, depois de escolher o pendrive.

1. **Gravar jogo novo como ZSO:** marque **Gravar como ZSO (só OPL novo)** antes de adicionar. Os jogos da lista
   "Para adicionar" passam a mostrar o modo "ZSO"; o programa comprime enquanto copia. Pode ser lento (compressão e
   conferência de cada bloco); dá para cancelar a qualquer momento, sem deixar rastro.
2. **Converter um jogo que já está no pendrive:** escolha o jogo na lista e clique **Converter ISO ↔ ZSO…**. ISO vira
   ZSO e ZSO vira ISO. O arquivo novo só aparece no fim, e o original só é apagado depois que o novo foi gravado e
   conferido. Cancelar, pendrive cheio ou arquivo em uso deixam o original intacto.

### Converter vários de uma vez (0.12.0)

Botão **Converter vários…** no alto da tela Jogos. A janela lista os jogos inteiros de PS2 (pastas `CD` e `DVD`), todos
desmarcados; jogos em partes (`ul.cfg`) e de PS1 não entram.

- Ordem: primeiro ISO → ZSO, do menor para o maior (cada um libera espaço para o próximo); depois ZSO → ISO.
- Espaço pedido: o maior momento da fila. Só existe um arquivo novo a mais por vez, porque o antigo sai depois de cada
  conferência por MD5. O que um ZSO → ISO cresceu continua ocupado; o que a compressão vai liberar não é contado.
- Motivo que não muda (nome já usado, mais de 4 GB em FAT32, arquivo ilegível) trava a linha. Falta de espaço não trava:
  se o primeiro ISO → ZSO couber, dá para começar, e cada jogo é conferido de novo na sua vez.
- A janela é a pergunta: depois de **Converter** não há outra. Cancelar para no jogo atual, sem mexer no original.

## Aviso do OPL 1.2

O ZSO só abre no OPL 1.2 (versão "latest"). Na aba **Apps**, instale essa versão no pendrive. Um OPL antigo mostra
o jogo na lista e trava ou dá tela preta ao abrir. O programa mostra esse aviso ao ligar a opção.

## Limite do FAT32

Pendrive em FAT32 só aceita arquivo de até 4 GB menos 1 byte. Um ZSO que ainda passa disso para durante a gravação,
apaga o arquivo parcial e avisa: grave como ISO com "OPL antigo (partir jogos)" ou use um pendrive exFAT. ZSO nunca
é partido em partes (não existe ZSO em `ul`), e só vai para as pastas `CD/` e `DVD/`.

## Fontes aceitas

Ao adicionar jogos (arrastar, "Escolher ISOs…", "Escolher pasta…"):

| Fonte | Observação |
|---|---|
| `.iso` | como sempre |
| `.zso` | lido por dentro (a conferência e o código do jogo funcionam); pode ser gravado como está, ou virar ISO |
| `.bin` e `.cue` de PS2 | só a trilha de dados vai; com trilhas de áudio o programa avisa. Um `.bin` de 2048 bytes por setor renomeado é tratado como ISO |
| Disco no leitor de CD/DVD | botão **Ler do leitor de CD/DVD…** |

**Disco no leitor:** sem leitor, o programa diz "Este computador não tem leitor de CD/DVD."; leitor vazio, "Coloque o
disco no leitor e tente de novo."; um só leitor com disco é lido direto; com mais de um, aparece a escolha. O disco
fica no leitor durante a cópia. O leitor só é lido, nunca escrito. O título vem da base de títulos pelo código do
jogo. Disco riscado que falha no meio da cópia cancela a cópia, apaga o arquivo parcial e avisa; limpe o disco e tente
de novo, ou use uma ISO.

## O que ficou de fora (de propósito)

- **Converter o acervo** (a pasta de jogos do computador): o programa só escreve no pendrive; a única exceção é renomear ISO do
  acervo (ver `docs/nomes-dos-jogos.md`). Gerar ZSO ou ISO nova no disco do computador viola essa regra. Depois veio a criação de ISO a partir de
  um ZSO do acervo, com as travas descritas em `docs/acervo-zso.md`.
- **ZSO em "Atualizar pendrive" e em "Organizar acervo":** essas telas continuam trabalhando só com ISO.
- **Converter vários jogos de uma vez:** o botão age no jogo escolhido na lista (a grade é de seleção única). A lógica
  já aceita uma lista; falta só a seleção múltipla na tela.
- **Gerar arquivo ISO/ZSO solto no computador** a partir do disco: pelo mesmo motivo da regra de escrita.

## Aprendizados

- **LZ4 próprio.** Nenhuma biblioteca de terceiro: o bloco LZ4 (formato de bloco, sem cabeçalho de quadro) foi
  escrito aqui, com o decodificador estrito igual ao do OPL e o compressor simples. Todo bloco comprimido volta pelo
  decodificador estrito e é comparado com o original antes de ser gravado; se não bater, vai cru. Um teste com bloco
  montado à mão segura a compatibilidade com o OPL de verdade, não só com o nosso leitor.
- **Alinhamento (`align`).** O índice guarda posições deslocadas; o programa escolhe o menor `align` pelo pior caso do
  arquivo (`< 2^31` → 0, `< 2^32` → 1, ...). Cada bloco começa em múltiplo de `1 << align`, com zeros no meio. Só
  comprime se o bloco, arredondado para esse múltiplo, ficar menor que 2048.
- **Leitor de CD/DVD só aceita setores inteiros.** `\\.\E:` falha em leitura que não seja múltiplo de 2048 em
  posição de setor; um fluxo interno (`SectorAlignedStream`) transforma qualquer leitura em leituras alinhadas. O
  tamanho vem de `IOCTL_DISK_GET_LENGTH_INFO`. Nenhum teste abre leitor de verdade: a lista de leitores passa por
  `IOpticalDriveService`, com fake nos testes.
- **ZSO fora do padrão de nome** no pendrive passa a ter código (arte e configuração funcionam), e "Conferir cópia" de
  um `.zso` bate com a ISO do acervo (o MD5 é da ISO descomprimida).
- **Efeito no Atualizar pendrive.** Como um `.zso` de nome livre agora
  tem o código lido de dentro do arquivo, o Atualizar pendrive deixa de tratá-lo como "sem código": o jogo entra no
  backup, pode ser renomeado para o formato de nome (mantendo `.zso`, como uma ISO) e ganha arte. Antes ele era
  ignorado nessas etapas.
- **Leitura do índice sob demanda.** O índice de um DVD tem de 8 a 17 MB; ler um `.zso` só para achar o código lê o
  cabeçalho, a primeira e a última entrada e, depois, só a janela de 4096 entradas em volta do bloco pedido (cada
  janela é conferida ao ser carregada). Assim a varredura do pendrive não lê o índice inteiro de cada jogo.
- **ISO9660, nunca UDF**, em todas as fontes.
- Decisões da construção: conversão age em um jogo por vez (ver acima).
