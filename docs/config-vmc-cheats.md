# Configurar jogo, memory card virtual e cheats

Para quem usa o PS2 Kit. Na aba **Jogos**, escolha um jogo de PS2 da lista "No pendrive" e
use os botões **Configurar…** e **Cheats…**. As duas janelas gravam nos arquivos que o OPL já lê, dentro do pendrive; o
PS2 Kit não precisa estar aberto para o OPL usar.

Formatos conferidos no código do OPL:
`docs/formato-cfg-vmc-cht.md`.

## Quando usar

- O jogo trava ou não abre no OPL: ligue um **modo de compatibilidade** (um de cada vez).
- O jogo precisa de um **memory card só dele** (ou você não quer misturar os saves): crie um memory card virtual.
- Quer **cheats** (vida infinita etc.): monte a lista na janela Cheats.

Jogo de PS2 sem código não tem essas janelas (o OPL não guarda configuração nem cheats para ele); o botão fica desligado
e diz por quê. Jogo de PS1 tem uma janela **Configurar…** própria (ver "Jogos de PS1" abaixo); o **Cheats…** fica
desligado para ele, com a dica "Para jogos de PS1, use Configurar… e o campo Outros comandos." As colunas **Config** e
**Cheats** mostram Sim ou Não; no PS1, **Config** diz se o jogo tem `CHEATS.TXT` e **Cheats** mostra "—".

## Jogos de PS1

Desde a etapa 10 (17/12/2026). **Nada foi testado num PS2.** O formato está em
[formato-cheats-popstarter.md](formato-cheats-popstarter.md).

**Configurar…** num jogo de PS1 abre a janela **Configurar jogo de PS1**, que grava o `CHEATS.TXT` que o POPStarter lê
na pasta de cada disco (`POPS\<nome do disco>\`). Mexa só se o jogo der problema, uma opção por vez:

- **Som e cenas:** uma escolha só (Normal, três para músicas ou vozes que faltam, e uma para o Resident Evil
  Director's Cut europeu). O POPStarter não aceita juntar estas; se o arquivo tiver duas, a janela abre sem escolha e o
  **Salvar** fica desligado até você escolher.
- **Imagem e abertura:** quatro caixas que podem ficar juntas (imagem lenta ou com falhas, trava ao abrir, TV por
  componente ou HDMI, suavizar).
- **Outros comandos:** todo o resto do arquivo, como estava (comentários, códigos, comandos que a tela não conhece). Um
  por linha, com `$` na frente; a janela avisa quantas linhas não começam com `$`.

O arquivo é mudado no lugar: o que você escreveu à mão continua igual, na mesma ordem. Na primeira vez que o programa
muda o arquivo de um disco, o original fica como `CHEATS.TXT.bak` na mesma pasta (e não é trocado nas vezes seguintes).
As opções valem para todos os discos do jogo; cada disco mantém os próprios outros comandos (se forem diferentes entre
os discos, o campo mostra e muda só os do disco 1, e a janela avisa). Tudo desligado e o campo vazio apagam o arquivo. `POPS\CHEATS.TXT`, que vale para todos os jogos, nunca é mexido; se existe, a janela avisa.

## Configurar…

A configuração do jogo fica em `CFG\<CÓDIGO>.cfg` no pendrive. O que você muda na janela só vale depois de **Salvar**;
**Cancelar** não grava nada. **Remover configuração** apaga o arquivo do jogo (o memory card e as cheats dele continuam
no pendrive) e pergunta antes.

### Compatibilidade

Seis modos, com o nome que o OPL usa. **Ligue só se o jogo travar ou não abrir**, um de cada vez, e teste:

| Modo | O que faz, em palavras simples |
|---|---|
| 1 – Leitura precisa | lê o disco com mais cuidado; use se o jogo travar ou falhar ao carregar |
| 2 – Leitura síncrona | lê passo a passo, mais devagar e mais seguro |
| 3 – Desligar ganchos do sistema | não deixa o jogo mexer nas funções do console; use se travar logo ao abrir |
| 4 – Pular vídeos | pula os vídeos; use se o jogo travar num vídeo |
| 5 – Simular DVD de duas camadas | faz o jogo achar que o disco tem duas camadas; use se travar no meio |
| 6 – Desligar a volta ao menu pelo controle (IGR) | desliga o atalho do controle que volta ao menu |

Quando você salva, o PS2 Kit marca a configuração como "ajustada por você". Assim a atualização de compatibilidade do
OPL não sobrescreve o que você escolheu. No OPL o jogo passa a mostrar "Customized".

### Memory card virtual (VMC)

É um arquivo `VMC\<nome>.bin` que o OPL usa como se fosse um memory card. Cada jogo tem dois slots; cada slot pode ficar
em **Não usar**, ou em **Usar** um cartão da lista. Um mesmo cartão pode servir a vários jogos, mas os **dois slots do
mesmo jogo não podem ser o mesmo cartão** (a janela avisa e não deixa salvar).

- **Criar novo:** escreva o nome (o padrão é `<CÓDIGO>_0` para o slot 1 e `<CÓDIGO>_1` para o slot 2, até 31 letras),
  escolha 8, 16, 32 ou 64 MB e clique em **Criar**. **8 MB bastam** para quase todos os jogos; os maiores só gastam espaço.
- O cartão criado já vem formatado. O PS2 Kit demora um pouco, porque grava o arquivo inteiro.
- **Use FAT32 e um pendrive sem fragmentação.** O OPL só usa o VMC se o arquivo estiver inteiro num pedaço só (contíguo). O PS2 Kit
  confere depois de criar; se o pendrive estiver fragmentado, ele apaga o arquivo e diz para liberar espaço ou formatar o
  pendrive. Na lista, cartões fragmentados ou que não são memory card aparecem cinza, com o motivo, e não dá para escolher.
- **exFAT:** a janela avisa que o memory card virtual pode não funcionar. Se o OPL reclamar, use um pendrive em FAT32.
- No PS2, ao abrir o jogo, se o arquivo do VMC não existir o OPL pergunta se segue com o memory card de verdade.
- Para ver os saves de um cartão, exportar um save (`.psu`) ou levar o cartão para o PCSX2, use **Memory cards…** na
  aba Jogos: ver [memory-card-por-dentro.md](memory-card-por-dentro.md).

### Vídeo (GSM)

Três escolhas: seguir a configuração geral do OPL, **forçar um modo de vídeo** (modo, deslocamento X e Y de -100 a 100 e
"Corrigir FIELD") ou **desligar o GSM só neste jogo**.

### Cheats

Liga ou desliga as cheats do jogo, e escolhe se **todas** valem ou se você **escolhe no PS2** antes de jogar (nesse
modo só a Mastercode fica ligada até você marcar as outras). Mostra quantas cheats o arquivo tem. **Editar cheats…** fecha
esta janela **sem salvar** (o que você mudou aqui se perde) e abre o editor de cheats do mesmo jogo.

### Informações

Gênero, lançamento, desenvolvedora e descrição: aparecem no tema do OPL que mostra essas informações.

### O que o PS2 Kit mantém sem mostrar

Se o arquivo tiver outras chaves (modo DMA, DNAS, ELF alternativo, PADEMU, macros de controle, OSD), o PS2 Kit **mantém**
como estão ao salvar, só não oferece para mudar.

## Cheats…

As cheats ficam em `CHT\<CÓDIGO>.cht`. Na janela, à esquerda a lista; à direita o nome e os códigos da cheat escolhida,
**um código por linha**, como `201F9A54 000003E7` (16 dígitos de 0 a 9 e A a F; os espaços tanto faz).

- **Só códigos sem criptografia (RAW).** O OPL não decifra códigos de CodeBreaker ou Action Replay: eles precisam ser
  convertidos antes (o PS2 Kit não converte).
- **+ Nova** cria uma cheat no fim; **Apagar** tira a escolhida; **↑** e **↓** mudam a ordem.
- **Mastercode:** uma cheat chamada "Mastercode", "Master Code" ou "Enable Code (Must Be On)" é o código que fica sempre
  ligado. O PS2 Kit grava a Mastercode **primeiro** no arquivo, onde o OPL espera.
- **Colar texto…** abre uma caixa embaixo da lista: cole o texto (o nome da cheat numa linha e os códigos nas linhas de
  baixo) e clique em **Usar este texto**. **Importar arquivo…** faz o mesmo com um arquivo `.cht`, `.txt` ou `.bak` (até 1 MB).
  Se a lista já tem cheats, o programa pergunta: **Sim** troca a lista pelas novas; **Não** junta as novas ao fim.
  Linhas que não viraram cheat (um nome sem código embaixo, por exemplo) são contadas: "N linhas não viraram cheat."
- Comentários com `#` ou `//` não aparecem na janela, mas os que vêm num arquivo ficam guardados e são gravados de volta: é
  neles que está o crédito de quem fez o cheat. Comentário escrito acima do nome acompanha aquela cheat.
- Ao trocar ou apagar um `.cht`, o anterior fica em `CHT\<CÓDIGO>.cht.bak` (só o último). Para voltar, **Importar arquivo…**.
- Mais de 255 linhas de código no total **não bloqueia** o Salvar: o limite de 255 do OPL vale para os códigos ligados, e no modo
  "Escolher no PS2" o arquivo pode ter mais. O editor só avisa: "Este arquivo tem mais de 255 linhas de código. No PS2, use
  \"Escolher no PS2\" e ligue só parte das cheats."
- **Antes de salvar** o programa confere e mostra, em vermelho acima do **Salvar**, o que está errado e o que fazer: nome
  vazio; nome com `#` ou `//`, com quebra de linha, parecido com um código ou com mais de 128 letras; cheat sem código;
  código que não tem 16 dígitos; mais de 250 cheats. Com problema, **Salvar** fica
  desligado.
- Ao salvar uma lista com cheats, se o jogo ainda não está com as cheats ligadas, o programa pergunta **"Ligar as cheats
  deste jogo no OPL?"**. Com Sim, liga no modo "Escolher no PS2" e não mexe no resto da configuração.
- **Lista vazia** com arquivo já existente: pergunta antes de apagar o `.cht`.

### Procurar cheat de tela larga

Busca o cheat que abre aquele jogo em 16:9 e mostra uma prévia. Nada entra na lista antes de **Juntar à lista**, e nada é
gravado no pendrive antes de **Salvar**.

- **De onde vem:** da coleção da comunidade [OPL-Widescreen-Cheats](https://github.com/PS2-Widescreen/OPL-Widescreen-Cheats), um arquivo por
  vez, só quando a pessoa clica. Quem cuida dela autorizou o uso em 14/12/2026
  (<https://github.com/PS2-Widescreen/OPL-Widescreen-Cheats/issues/91>). Nenhum cheat vai dentro do programa.
- **Para desligar no PS2:** nos arquivos da coleção a tela larga vem dentro da Mastercode, que o OPL deixa sempre ligada. O PS2 Kit
  separa em "Mastercode" e "Tela larga (16:9)". Colar ou importar um arquivo assim também oferece separar.
- **Mastercode:** se a lista já tem um código principal, ele continua sendo usado. Se ele estiver numa cheat com outro nome, a
  prévia avisa para ligar as duas no PS2.
- **Edição do jogo:** muitos arquivos dizem para qual programa foram feitos (um número chamado CRC). O PS2 Kit calcula o
  do jogo no pendrive e diz se é a mesma edição, se é outra, ou que não deu para conferir. Também avisa quando a Mastercode não
  combina com o programa do jogo.
- **O que fica de fora:** partes que o autor separou com um título próprio e que mudam outras coisas (vida, dinheiro, 480p); a
  prévia diz quais. Ajustes que o autor misturou aos códigos de tela larga, sem título, entram junto.
- **Sem internet:** usa a última cópia baixada, com a data, se houver. O arquivo baixado vale por 24 horas.
- **Se travar:** desligue as cheats em Configurar… ou apague a "Tela larga (16:9)" da lista.

**Nada disso foi conferido num PS2.** Conferido no computador em 14/12/2026: os 3.611 arquivos da coleção passaram pela leitura
(um não tem cheat de tela larga utilizável) e a busca foi feita com 5 jogos reais. Há relatos, na própria coleção, de arquivos que travam ou
dão tela preta.

## Configurações antigas

Se o pendrive tem jogos com configuração gravada por um OPL antigo, aparece no alto da lista a linha **"N jogos têm
configuração de OPL antigo."** com o botão **Atualizar**. Ele mostra a lista dos jogos, pede confirmação, converte todos e
diz quantos mudou. O que muda: o "pular vídeos" antigo vira o modo 4, a chave `$CallbackTimer` sai e os bits dos modos que
o OPL novo não usa são limpos. Ao salvar um jogo pela janela Configurar, a conversão também é aplicada a ele.

## O que fica de fora

- **Jogos de PS1:** só a janela Configurar (o `CHEATS.TXT` do POPStarter). Não há janela Cheats para eles, nem
  conversão de GameShark; os códigos vão à mão no campo **Outros comandos**.
- **CFG-DEV:** essa pasta não existe no OPL (é coisa do OPL Manager).
- **Configuração geral** (`conf_game.cfg`): o programa só mexe nas configurações **por jogo**.
- **Baixar outros cheats da internet** (só os de tela larga) e **decifrar** CodeBreaker ou Action Replay.

## Testes no PS2 (ainda por fazer)

Nada daqui foi conferido num PS2 de verdade; os testes automáticos só mexem em pastas de teste. Roteiro:

1. **Modo de compatibilidade.** Num jogo qualquer, ligue o **Modo 1** em Configurar…, salve, ponha o pendrive no PS2 e
   abra o OPL. O jogo deve mostrar **"Customized"** (configuração personalizada) e o modo ligado nas opções do jogo.
2. **Memory card virtual.** Crie um memory card de **8 MB** para um jogo, salve a configuração, abra o jogo no PS2, grave
   um save e saia. Abra o jogo de novo e confira que o save voltou. Confira também que, no pendrive, o arquivo
   `VMC\<nome>.bin` existe e tem 8 MB.
3. **Cheats.** Monte um `.cht` com uma **Mastercode** e uma cheat de verdade (vida infinita, por exemplo), salve e aceite
   "Ligar as cheats deste jogo no OPL?". No PS2, abra o jogo: o OPL deve mostrar a lista das cheats para você
   **escolher** (modo "Escolher no PS2"). Ligue a cheat e confira o efeito no jogo.
4. **exFAT.** Repita os três testes num pendrive em **exFAT** e anote o que mudar (em especial o memory card virtual, que
   o programa avisa que pode não funcionar).
5. **Olhar as janelas.** Nenhum teste automático abre as janelas Configurar e Cheats com o visual real: abra as duas,
   mude de tamanho, e confira textos e botões.
