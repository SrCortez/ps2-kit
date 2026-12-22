# ISO, ZSO, CSO, pacotes, disco e BIN/CUE

O formato do ZSO, conferido no código
do OPL, está em `docs/formato-zso.md`.

## O que é ZSO

É a ISO comprimida, bloco a bloco (2048 bytes por bloco, compressão LZ4). Um jogo costuma ficar de 10% a 40% menor, e
o PS2 lê direto do pendrive: não precisa descomprimir antes.

**Quando usar:** pendrive pequeno, ou jogo grande demais para o espaço que sobra. Jogos que já vêm comprimidos
(vídeos, música) quase não encolhem; o programa grava esses blocos como estão.

## Como usar

Aba **Jogos**, depois de escolher o pendrive.

1. **Gravar jogo novo como ZSO:** escolha **Compactado (ZSO)** nas opções de gravação antes de adicionar. Os jogos da lista
   "Para adicionar" passam a mostrar o modo "ZSO"; o programa comprime enquanto copia. Pode ser lento (compressão e
   conferência de cada bloco); dá para cancelar a qualquer momento, sem deixar rastro.
2. **Converter um jogo que já está no pendrive:** escolha o jogo na lista e clique **Converter ISO ↔ ZSO…**. ISO vira
   ZSO e ZSO vira ISO. O arquivo novo só aparece no fim, e o original só é apagado depois que o novo foi gravado e
   conferido. Cancelar, pendrive cheio ou arquivo em uso deixam o original intacto.

### Converter vários de uma vez (0.12.0)

Botão **Converter vários…** no alto da tela Jogos. A janela lista os jogos inteiros de PS2 (pastas `CD` e `DVD`), todos
desmarcados; jogos em partes (`ul.cfg`) e de PS1 não entram. Jogo em partes vira ISO só pelo botão **Voltar para ISO…**
(o mesmo botão "Converter ISO ↔ ZSO…", que muda de nome quando o jogo escolhido está em partes; ver `docs/formato-ul-cfg.md`).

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
apaga o arquivo parcial e avisa: grave como ISO com "Em partes (OPL antigo)" ou use um pendrive exFAT. ZSO nunca
é partido em partes (não existe ZSO em `ul`), e só vai para as pastas `CD/` e `DVD/`.

## Fontes aceitas

Ao adicionar jogos (arrastar, "Escolher ISOs…", "Escolher pasta…"):

| Fonte | Observação |
|---|---|
| `.iso` | como sempre |
| `.zso` | lido por dentro (a conferência e o código do jogo funcionam); pode ser gravado como está, ou virar ISO |
| `.bin` e `.cue` de PS2 | só a trilha de dados vai; com trilhas de áudio o programa avisa. Um `.bin` de 2048 bytes por setor renomeado é tratado como ISO. `.cue` que aponta para o `.bin` com outro nome é corrigido com o `.bin` certo da mesma pasta, pela regra dos jogos de PS1 (Etapa 10; ver `docs/atualizar-pendrive.md`) |
| Disco no leitor de CD/DVD | botão **Ler do leitor de CD/DVD…** |
| `.cso` (versões 0 e 1) | lido por dentro, como o `.zso`. **Nunca vai como está**: vira ISO, partes `ul` ou ZSO (nada do que li do OPL fala de CSO). Versão 2 e bloco fora de 2048 B a 1 MiB são recusados com o texto que manda converter (Etapa 9) |
| ISO dentro de `.zip` ou `.7z` | lida direto do pacote, **sem extrair no computador**. O pacote tem de ter **uma** `.iso` só (em qualquer pasta; arquivos vazios e sobras `__MACOSX` não contam). A linha diz "A ISO será lida direto do pacote, sem extrair neste computador." (Etapa 9) |
| `.chd` e `.nrg` | recusados com "O PS2 Kit não lê .chd nem .nrg. Converta o arquivo para ISO e escolha a ISO." |

**Pacotes (`.zip` e `.7z`), como funciona.** O pacote só anda para a frente; o leitor da ISO precisa pular (setor 16,
pasta raiz, `SYSTEM.CNF`, pasta raiz de novo). `Packages/PackageIsoStream` guarda os primeiros 4 MiB na memória, avança
descompactando e jogando fora, e para voltar além dos 4 MiB fecha a entrada e abre de novo. Quando uma abertura lê do
primeiro ao último byte, confere o tamanho e o CRC-32 do pacote (código próprio, `Packages/Crc32`) **antes** de entregar
o último trecho: se não bater, a cópia para e o `.part` do pendrive é apagado. Nunca lê mais de um byte além do tamanho
declarado. O `.7z` usa a SharpCompress (já no programa), só na leitura síncrona. Tamanho máximo da ISO: 9.000.000.000
bytes. Com senha, danificado, com método que o .NET não lê ou sem memória: texto próprio, sempre mandando extrair ou
copiar de novo. Numa pasta, pacote sem ISO, só com `.bin`/`.cue`/`.zso`/`.cso`, com ISO que não é de PS2, que não é
ISO9660 (outro videogame) ou de tamanho que não é de disco fica de fora sem linha própria (pasta de PS1 tem muitos
`.zip`); **uma** linha de aviso embaixo da lista diz quantos ficaram de fora e manda extrair se algum for jogo de PS2.
Com duas ISOs, senha ou dano, aparece com a explicação. O **acervo** continua só com `.iso`.

**Arquivo trocado depois da leitura:** ao copiar, nos três modos, o tamanho da imagem é conferido com o lido na lista;
se mudou, a cópia é recusada com "O arquivo do jogo mudou depois de ser lido. Tire o jogo da lista, escolha o arquivo de
novo e copie." (`Copy/SourceChangedException`). A cópia inteira roda fora da thread da tela (abrir um `.7z` sólido pode
levar minutos antes do primeiro byte).

**Medido em 17/12/2026** (este computador, arquivos gerados pelo programa de medição numa pasta temporária e apagados
depois; ISO de PS2 sintética de 150 MB, um terço aleatório e o resto repetido; `.7z` feito com o 7-Zip instalado,
LZMA2 nível 5):

| Fonte | Tamanho | Ler o código | Conferir cópia (MD5 da ISO inteira) | Pico de memória |
|---|---|---|---|---|
| `.iso` | 150,5 MB | 0,05 s | 0,3 s | 29 MB |
| `.cso` | 64,4 MB | 0,05 s | 0,6 s | 35 MB |
| `.zip` | 53,3 MB | 0,05 s | 0,5 s | 35 MB |
| `.7z` | 52,5 MB | 0,10 s | 0,9 s | 106 MB |
| `.7z` sólido, com 30 MB antes da ISO | 84,0 MB | 0,13 s | 0,9 s | 137 MB |
| `.zip` com o `SYSTEM.CNF` no fim da ISO | 53,3 MB | 0,25 s | — | 33 MB |
| `.7z` com o `SYSTEM.CNF` no fim da ISO | 52,5 MB | 0,59 s | — | 104 MB |

O MD5 saiu igual nas cinco fontes. Cancelar o "Conferir cópia" no meio parou em 2 a 5 ms, e cancelar a leitura do código
do `.7z` com o `SYSTEM.CNF` no fim parou em 7 ms; nos dois casos o pacote ficou livre (aberto sem compartilhamento logo
depois). Nenhum arquivo novo na pasta `TEMP` (3020 antes e depois) e o espaço livre do C: variou menos de 1 MB.
**Limites da medida:** dados sintéticos descompactam bem mais rápido que um jogo de verdade; ISO acima de 4 GB (zip64) não
foi medida por falta de espaço no disco; a cópia para pendrive não foi medida. Ficam no roteiro
`docs/testes/2026-12-17-mais-formatos.md`. Se um `.7z` de DVD levar mais de 10 minutos, a observação da linha deve ganhar
"Pode demorar vários minutos."

**Disco no leitor:** sem leitor, o programa diz "Este computador não tem leitor de CD/DVD."; leitor vazio, "Coloque o
disco no leitor e tente de novo."; um só leitor com disco é lido direto; com mais de um, aparece a escolha. O disco
fica no leitor durante a cópia. O leitor só é lido, nunca escrito. O título vem da base de títulos pelo código do
jogo. Disco riscado que falha no meio da cópia cancela a cópia, apaga o arquivo parcial e avisa; limpe o disco e tente
de novo, ou use uma ISO.

## Conferir com o Redump (Etapa 9)

O [Redump](https://redump.info) registra as somas (MD5, SHA-1, CRC) dos discos originais. Na janela **Conferir cópia…**
da aba Jogos, depois do MD5 do pendrive (e do acervo, quando acha o jogo lá), o programa compara com a lista do
PlayStation 2 do Redump, **se a pessoa escolheu uma**.

- **O programa nunca baixa nada do Redump.** O botão **Abrir o site do Redump** só abre `https://redump.info/downloads`
  no navegador; a pessoa baixa a lista lá e escolhe o arquivo em **Escolher a lista…** (`.dat`, `.xml` ou o `.zip` como
  vem do site, com um `.dat` dentro). O `robots.txt` do site barra robô na pasta das listas, e o site diz que os dados
  são de domínio público; o cartão está em `docs/cartoes-etapa-09.md`.
- A lista escolhida é conferida inteira e só então copiada para a pasta de dados do programa (`redump\ps2.dat`, gravada
  como `.part` e trocada no fim). Arquivo que não é a lista do PS2 deixa a lista antiga como estava. Depois disso o botão
  vira **Trocar a lista…** e a janela mostra "Lista de <versão>, com <n> discos.".
- **Leitura** (`Core/Redump/RedumpList`): XML lido para a frente, sem DTD, sem buscar nada fora, entidades limitadas;
  no máximo 64 MiB e 200.000 arquivos. Guarda só o MD5 de cada arquivo e o nome do jogo. O cabeçalho tem de dizer
  "PlayStation 2"; lista de outro videogame é recusada com o nome dele.
- **O que a janela diz**, sempre com "Redump:" na frente:
  - MD5 na lista: "esta cópia é igual a uma cópia conhecida: <nome>."
  - Fora da lista, imagem de DVD: "esta cópia é diferente de todas as conhecidas na lista. Isso é normal em jogo
    traduzido ou modificado, porque qualquer mudança altera o MD5. Não quer dizer que o jogo não funciona." Nunca
    "estragada" nem "corrompida": tradução e patch mudam o MD5 de propósito.
  - Fora da lista, imagem de até 700 MiB (o mesmo limite de CD do `DiscInspector`): "não dá para comparar. A lista
    guarda os jogos de CD em outro formato, e a soma nunca bate com a de uma ISO." O Redump guarda CD como BIN/CUE
    (2352 bytes por setor), então o MD5 de uma ISO de CD nunca bate. Jogo de CD **nunca** é acusado.
  - Pendrive e acervo com MD5 diferentes: as duas somas são procuradas, uma linha para cada ("Redump, cópia do
    pendrive: …" e "Redump, cópia do acervo: …"). Com MD5 iguais, uma linha só.
- Sem acervo ou sem o jogo no acervo, a cópia do pendrive é comparada do mesmo jeito. Cancelar não mostra nada do Redump.
- **Não provado:** nenhuma lista real foi baixada (o `robots.txt` barra robô ali). O leitor segue o formato de "datfile"
  descrito no desenho (cabeçalho com `<name>`, cada `<game>` com `<rom md5=…>`), e os testes usam listas inventadas; a
  primeira lista baixada de verdade fica no roteiro `docs/testes/2026-12-17-mais-formatos.md`.

## O que ficou de fora (de propósito)

- **Converter o acervo** (a pasta de jogos do computador): o programa só escreve no pendrive; a única exceção é renomear ISO do
  acervo (ver `docs/nomes-dos-jogos.md`). Gerar ZSO ou ISO nova no disco do computador viola essa regra. Depois veio a criação de ISO a partir de
  um ZSO do acervo, com as travas descritas em `docs/acervo-zso.md`.
- **ZSO em "Atualizar pendrive" e em "Organizar acervo":** essas telas continuam trabalhando só com ISO.
- **Converter vários jogos de uma vez:** o botão age no jogo escolhido na lista (a grade é de seleção única). A lógica
  já aceita uma lista; falta só a seleção múltipla na tela.
- **Gerar arquivo ISO/ZSO solto no computador** a partir do disco: pelo mesmo motivo da regra de escrita.
- **Pacotes** (Etapa 9): escolher entre várias ISOs do mesmo pacote, pacote com senha, `.rar`, volumes divididos
  (`.7z.001`, `.z01`), pacote dentro de pacote e pacote no acervo. **CSO**: criar `.cso`, versão 2. **`.nrg`**: só com
  um arquivo de exemplo feito de disco próprio; **`.chd`**: pediria biblioteca de terceiro. **Redump**: baixar a lista
  com um clique (o programa nunca baixa do Redump), comparar SHA-1 e ler a lista de CD em BIN/CUE.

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
