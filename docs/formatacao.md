# Como o PS2 Kit formata um pendrive

Código em `src/PS2Kit.Core/Formatting`. Quem manda na ordem é o `DiskFormatter`; quem grava é o `WindowsDiskOps`, com as
chamadas do Windows em `DiskDevice` e os formatos de bytes em `DiskNative`.

## A ordem, e o porquê

| # | Passo | Por quê |
|---|---|---|
| 1 | Ler a lista de discos e comparar a identidade inteira (número, série, `UniqueId`, tamanho e `LayoutId`) | O pendrive pode ter sido trocado depois da escolha |
| 2 | `DiskPolicy` e as contas do `FormatPlan` (e do FAT32 próprio) | Toda recusa previsível acontece com o pendrive intacto |
| 3 | Travar **todos** os volumes do disco, provar o disco de novo numa alça nova e só então desmontar | Arquivo aberto impede a trava, e nada foi apagado. Nunca desmontamos sem trava |
| 4 | Ler a lista de novo e comparar a identidade inteira, com a trava na mão | Fecha a janela entre o passo 1 e a trava |
| 4a | Abrir o disco só para leitura, provar **nessa alça** que é o escolhido e ler o bloco 0. Com a marca do formato clássico do PS2 (APA), parar sem gravar, a menos que o pedido traga a marca desse mesmo bloco 0 | O Windows mostra esse disco como vazio, mesmo cheio de jogos e saves. Ver "Disco no formato clássico do PS2" |
| 5 | Registrar "vai apagar" no log | Fica escrito qual disco, antes da primeira gravação |
| 6 | Abrir o disco físico, conferir **nessa alça** e zerar 3 áreas de 1 MiB (início, fim e começo da partição) | Última prova antes da primeira gravação |
| 6a | Setor de 512: apagar a tabela, esperar até 3 s pelo fim dos volumes antigos, conferir a alça e a marca e gravar um FAT32 na posição da partição | Ver "Por que o FAT32 vem antes da tabela" |
| 6b | Conferir a alça e a marca de novo, criar o MBR com **uma** partição do tipo do perfil e ler de volta | A tabela só aparece com o sistema de arquivos pronto |
| 7 | Soltar a trava e conferir a identidade, agora sem o `LayoutId` (ele acabou de mudar) | O Windows precisa montar a partição nova |
| 8 | Esperar o Windows montar o FAT32. No exFAT, o `Format` do Windows grava por cima, pela partição e nunca só pela letra | A letra pode mudar de dono |
| 9 | Conferir a identidade outra vez e criar as pastas | |
| 10 | Comparar cada campo com o plano: MBR, 1 partição, tipo, não ativa, início, sistema de arquivos, cluster, nome e letra | O `Format` do Windows não avisa toda falha sozinho |
| 11 | Gravar, descarregar, ler sem cache e apagar um arquivo de 1 MiB | Só depois disso aparece "Pronto" |

A trava do passo 3 é tentada por até 10 segundos em cada volume (eram 3). Passou disso, recusa: esta trava nunca é forçada.

Do começo ao fim, e também no teste de capacidade, o Windows é avisado para não suspender o PC (`KeepAwake`,
`SetThreadExecutionState`, na mesma thread que trabalha). O aviso é desfeito em todos os finais. Ele não impede fechar a tampa
nem mandar suspender, e a tela pode apagar.

### Por que o FAT32 vem antes da tabela

Antes, a tabela nova mostrava um volume ainda sem sistema de arquivos, e só depois ele era formatado. No diagnóstico em VHD
houve 21 falhas em 60 tentativas:

- em 19 há retrato de quem segurava o volume, e nas 19 o único outro processo era o LibreHardwareMonitor. Só 2
  das esperas anotadas chegaram a 60 s ou mais; as outras pararam antes (20 a 25 s) ou não foram anotadas;
- as outras 2 foram na preparação (código 43006), uma delas em disco em branco e com o fluxo do programa;
- as sequências em que o FAT32 é gravado antes da tabela passaram em 18 de 18.

Isso é **correlação forte, não prova**: nada foi medido com o monitor fechado. A conclusão usada é que mostrar um volume sem
sistema de arquivos é o ponto fraco, até em disco em branco.

- **FAT32, setor de 512, qualquer tamanho:** o FAT32 gravado antes da tabela já é o definitivo. O volume novo não é travado.
- **exFAT, setor de 512:** um FAT32 provisório de 512 MiB no começo da partição, só para o volume montar. O `Format` do
  Windows formata por cima, com `Force` (ver "A única etapa forçada").
- **Setor de 4096:** o caminho antigo (tabela e depois `Format`), com o ponto fraco. FAT32 acima de 32 GiB é recusado.

**O que o Windows permite gravar.** Segundo a Microsoft, uma gravação pela alça do disco só passa se os setores estiverem fora
de qualquer volume, ou num volume travado ou desmontado de propósito, ou num volume sem sistema de arquivos montado além do
RAW ([WriteFile](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-writefile)). Abrir o disco exige
administrador ([CreateFile](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew)). A trava vale
até ser solta, e volume desmontado **sem** trava pode ser montado de novo por qualquer programa
([FSCTL_LOCK_VOLUME](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ni-winioctl-fsctl_lock_volume)). Por isso as
travas dos volumes antigos ficam presas até a tabela nova estar gravada.

**Mídia removível.** Num pendrive, com a tabela vazia, o Windows pode continuar mostrando um volume no disco inteiro. Então
"nenhum volume no disco" não é exigido: esperamos no máximo 3 s e seguimos. O que se exige é a tabela lida de volta sem
partições, ou com uma só começando no byte 0. Se o Windows recusar a gravação, a formatação para com o texto de "outro programa
está usando". Não usamos `FSCTL_ALLOW_EXTENDED_DASD_IO`, nenhuma gravação é forçada e o `Format` não é
repetido às cegas.

### A única etapa forçada

**Decisão do projeto** (só nessa etapa): o `MSFT_Volume.Format` que grava o exFAT final vai com `Force=true`.

- **Motivo:** no teste em VHD de 02/12/2026 (com o
  LibreHardwareMonitor aberto) passaram 9 de 13. O FAT32 passou em disco novo e em disco usado, mas 3 cenários de exFAT em disco
  usado falharam **depois de apagar**: o Windows recusou o `Format` (43006) e o programa citado foi o LibreHardwareMonitor. O FAT32
  provisório sozinho não bastou. A quarta falha, no FAT32 10 vezes, foi uma recusa na trava inicial, na rodada 2, com nada apagado.
- **Quando** (`FormatPlan.MayForceFormat`): só se o perfil é exFAT, o setor é de 512 **e** o volume tem o número de série
  aleatório do FAT32 provisório que esta formatação gravou. As provas de sempre (`RequireWritten`, `RequirePartition`) continuam
  logo antes da chamada. Na mesma alça da última prova, o primeiro setor da partição é relido sem cache: se não for mais o FAT32
  provisório com aquela série, o `Format` não é chamado e a formatação para.
- **Onde não vale:** trava inicial e tudo antes de apagar, FAT32, setor de 4096 e preparação dos testes. Ali vai `Force=false`.
- **Custo:** um programa que acabou de abrir esse volume perde o acesso a ele. O volume é novo e só tem o FAT32 provisório vazio.
- **Cartão trocado: `Force` piora.** Se o cartão for trocado entre a última prova e o `Format`, e o caminho do volume for o mesmo, o
  cartão novo seria formatado. Sem `Force`, o Windows ainda poderia recusar se esse cartão estivesse em uso; com `Force`, essa
  barreira talvez não exista. A releitura da série diminui o intervalo: antes ela era lida antes da busca do volume no WMI (até 30 s).
  **Sobra** o tempo entre essa releitura e o `Format` começar de fato.
- **Risco do cartão trocado aceito pelo projeto**, com a condição de avisar: a tela Formatar diz para não tirar nem trocar
  o pendrive ou o cartão **antes** de confirmar e durante a formatação, e o LEIA-ME também. A decisão de forçar só nessa etapa não cobria
  esse ponto. Teste em pendrive ou cartão real continua precisando do ok do dono do aparelho, na hora.
- **Uma vez só:** depois da chamada forçada, uma falha não é tentada de novo, nem se o volume sumir.
- **Depois do `Format`:** o volume pode ter sido desmontado à força. O programa procura a partição de novo, pelo disco e pela
  posição, e espera até 30 s o Windows mostrar o exFAT antes da letra e das pastas. Uma falha passageira nessa procura não conta
  como erro; a prova do disco é refeita a cada vez e, se falhar, para. `ReadBack` e a conferência com o plano vêm
  depois, como antes.
- **NÃO está provado** que `Force` funciona enquanto outro programa segura o volume. A
  [página da Microsoft](https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/format-msft-volume) só diz que o valor
  força a formatação, sem explicar o efeito.
- **Teste em VHD de 02/12/2026, 23:12**: passaram 12 de 13.
  - Todos os testes de exFAT passaram: em disco novo, sobre GPT com NTFS, duas vezes seguidas e 10 de 10, com 0 recusas.
  - **Limite:** o relatório não registra que `Force` foi usado, nem que o LibreHardwareMonitor estava aberto durante os testes de exFAT.
    O monitor só é citado no teste de FAT32 10 vezes. Pelo código daquela data, é muito provável que o `Format` tenha ido com
    `Force`, mas isso é dedução. O relatório não prova que `Force` vence um programa que segura o volume.
  - **Mudança posterior:** o tratamento de "volume em uso na última prova" (último item desta lista) veio depois
    desta execução. O código rodou nas execuções de 03/12, abaixo, mas em nenhuma o volume estava em uso nesse ponto.
  - **Daqui em diante** o log diz, depois da chamada, `Format do Windows com Force: sim` ou `não`, também quando ela falha. Sem
    essa linha, o `Format` do Windows não foi chamado, ou o processo morreu durante a chamada.
  - A única falha foi o FAT32 de 64 GiB, 10 vezes: a rodada 1 passou e a rodada 2 foi recusada 6 vezes na **trava inicial**, de 23:16:52 a
    23:18:26, com o LibreHardwareMonitor citado e o disco conferido igual ao de antes em todas. Nada falhou depois de apagar.
- **Testes em VHD de 03/12/2026** (nos dois, `Force: sim` nas 15 vezes em que o `Format` foi chamado):
  - 10:58: 12 de 13. O LibreHardwareMonitor estava fechado no começo;
    a tarefa agendada dele, que repete a cada 5 minutos, o abriu de novo no meio (visto a partir de 11:02:28, em amostras a cada ~11 s).
    Antes disso, nenhuma recusa. Depois, o FAT32 de 64 GiB 10 vezes passou nas rodadas 2 a 4 e foi recusado 6 vezes na trava inicial da
    rodada 5, com o monitor citado e o disco igual ao de antes. Quatro `Format` com `Force` rodaram com o monitor aberto e
    deram certo, mas não se sabe se ele segurava o volume.
  - 11:18: **13 de 13**, com a tarefa do monitor desligada e nenhuma das
    36 amostras com ele aberto. exFAT 10 de 10 e FAT32 de 64 GiB 10 de 10, com 0 recusas.
  - Os relatórios não anotam o monitor; a informação vem das anotações de quem rodou os testes. É uma correlação forte entre o monitor e
    as recusas, vista numa máquina só.
- **O que isso quer dizer para quem usa:** com o monitor aberto, a trava inicial pode ser recusada por mais de um minuto e meio. Nada é
  apagado. É preciso fechar o programa citado e formatar outra vez. A trava inicial continua sem forçar.
- **Volume em uso na última prova:** se abrir o volume ou ler o primeiro setor for recusado por estar em uso, o `Format` não é chamado
  e o texto é o de "outro programa pode estar usando", com os nomes quando a consulta os dá. Disco não confirmado continua com o texto dele.

Cancelar vale até o passo 5. Depois disso o pedido é ignorado até o fim: parar no meio só deixaria um pendrive
inutilizável.

Não usamos `Clear-Disk`/`MSFT_Disk.Clear`/`Initialize`: medido em VHD, o `Clear` apaga com arquivo aberto e sem erro.

## O que prova que é o disco certo

- **Disco físico** (`\\.\PhysicalDriveN`), na própria alça que grava e logo antes da primeira gravação:
  - tipo de conexão USB, SD ou MMC, e igual ao da lista. Disco interno é recusado mesmo que a lista concorde;
  - número de série igual. A regra é uma só: tirar espaços e NUL das pontas (`DiskInfo.Clean`) e comparar caractere por
    caractere. Em 02/12/2026 as duas fontes deram o mesmo texto em SATA, NVMe e USB deste PC. Se num aparelho derem
    textos diferentes (por exemplo, série com símbolos estranhos), o programa **recusa**;
  - tamanho exato em bytes e `LayoutId` igual;
  - não é o disco onde está a pasta do Windows;
  - valor que não dá para ler = recusa.
- **Volumes travados:** a lista vem do Windows (todos os volumes do PC), cada um conferido por
  `IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS` na própria alça. Volume que o catálogo mostrou e não foi achado = recusa.
- **Depois da tabela nova:** o disco precisa ter a assinatura aleatória que acabamos de gravar, além de tipo, série e
  tamanho.
- **Enquanto o disco não tem tabela:** tipo, série, tamanho e "não é o disco do Windows" são conferidos na mesma alça, antes e
  depois de gravar o FAT32. Isso não basta num leitor de cartão, que pode manter os três com outro cartão dentro. Por isso há uma
  **marca aleatória** de 4 KiB (`MarkedDisk`), nos últimos 4 KiB do primeiro MiB: depois dos setores do MBR e do GPT (0 a 33) e
  antes da partição.
  - Vai **dentro da primeira gravação**, junto com os zeros, para não haver intervalo entre a última prova e a marca.
  - É relida do aparelho, sem cache do Windows, antes de cada uma das outras áreas zeradas, antes de apagar a tabela, antes do
    FAT32, a cada 4 MiB dele, em cada descarga e antes de criar o MBR. Nas descargas e nas provas em volta do FAT32, a tabela lida
    também precisa continuar vazia.
  - Se falha, nada mais é gravado, nem o setor 0 que o `Fat32Writer` zeraria depois de um erro. O texto é o de pendrive trocado,
    com "deve ser considerado apagado".
  - Fica no disco. Zerar antes do MBR deixaria a tabela sem prova logo antes; nada lê esse espaço, e a próxima formatação grava
    por cima.
  - O que sobra: uma troca entre uma releitura e a gravação seguinte (até 4 MiB de FAT32, ou uma chamada). Gravação que sairia da partição é recusada antes de acontecer (`PartitionStream`).
- **Partição a formatar:** um único trecho, no disco N, com o início e o tamanho do plano. No `MSFT_Volume.Format` o Windows usa a trava dele, então a conferência acontece
  imediatamente antes da chamada e o alvo é o caminho `\\?\Volume{...}\`. Esse caminho **não** é garantia sozinho: em mídia
  removível ele pode ser o mesmo para outro cartão. Se o caminho sumir (o Windows pode trocar o volume logo depois da
  tabela nova), o programa prova o disco e procura a partição de novo, até 3 vezes.
- **Pasta do log:** entra nos caminhos protegidos, já resolvida. Se for um atalho para o pendrive escolhido, recusa.

Disco sem número de série: aceito só se as **duas** fontes disserem que não há série. Nesse caso valem tipo, tamanho e
`LayoutId`. Dois pendrives iguais, sem série e em branco continuam indistinguíveis (limite já descrito em `DiskIdentity`).

## O que faz parar, e o que dizemos

- **Nada foi apagado:** disco trocado ou sumido, disco não permitido, tamanho impossível, volume em uso, disco que não deu
  para ler ou abrir (texto separado do "em uso"), recusa na alça do disco, cancelamento.
- **O que havia deve ser considerado apagado e é preciso formatar de novo:** qualquer falha depois que a gravação
  começou, inclusive conferência que não bateu.
- **O Windows recusou** (volume em uso, ou `Format` com 43006): o texto diz que outro programa pode estar usando o
  pendrive e manda fechá-lo; não fala em cabo solto. Vale também quando o volume está lá mas o FAT32 não monta em 30 s. Se a consulta
  de processos devolver de 1 a 3 nomes, eles são citados como "Pode ser". Processos do próprio Windows nunca são citados. Com mais nomes, nome
  desconhecido ou consulta que falha, o texto sai sem nomes. A consulta é só leitura e nunca esconde o erro original. Os nomes
  ficam na tela, nos detalhes e no log deste PC; não são enviados a lugar nenhum.
- Nos dois casos o texto diz que o PC não foi afetado. Mensagem crua do Windows só aparece em "Detalhes".

- **Marca perdida no meio da gravação:** o texto cita troca ou desconexão e também pendrive falsificado ou com defeito, que pode não
  guardar o que foi gravado, e manda usar outro.
- Depois que a gravação começou, os textos falam em "disco" (o mesmo caminho formata pendrive, cartão e HD em adaptador
  USB). Antes dela, nas recusas que já existiam, continuam falando em "pendrive".

### Disco no formato clássico do PS2

Vale para **todos os objetivos**, inclusive o formatar de **Atualizar pendrive**, sempre no passo 4a: com os volumes
travados, depois da segunda conferência e antes da primeira gravação (decisão de 17/12/2026).

- `IDiskOps.ReadFirstSector` abre o disco com `Access.Read`, prova o disco nessa alça (`RequireChosen`) e devolve o
  primeiro setor (512 ou 4096 bytes). Não grava nada.
- `ApaHeader.IsIn`: `A`, `P`, `A` e um byte zero a partir do byte 4 (ps2sdk, `libapa`). Sem a marca, a formatação segue
  com os mesmos bytes e a mesma ordem de antes.
- Com a marca, a recusa leva `DiskFailure.Kind = ApaFound`, `Untouched = true` e `DiskFailure.ApaMark`: o SHA-256 dos
  primeiros 512 bytes, em hexadecimal maiúsculo (`ApaHeader.Mark`). O texto fala em "disco": "Este disco está no formato
  clássico do PS2 e pode ter jogos e saves. O PS2 Kit parou sem apagar nada."
- Falha ao ler, setor com menos de 512 bytes ou qualquer exceção: para, sem apagar ("Não consegui ler o começo deste
  disco…"). Falha fechada.
- **A autorização fica presa ao conteúdo, não à identidade.** O pedido ao processo elevado (versão 2) leva
  `EraseApaMark` (64 caracteres `0-9A-F`, conferidos no canal; nulo sem autorização), em qualquer objetivo. O processo
  elevado só apaga se a marca do bloco 0 lido agora for **igual** à autorizada. Diferente: para de novo, com a recusa e
  a marca novas, e "A marca do bloco 0 não é a autorizada" nos detalhes. Isso cobre dois discos com a mesma identidade
  (sem número de série, mesmo tamanho, mesmo adaptador). Marca enviada para disco sem a marca APA: não atrapalha, segue.
- O canal recusa mensagem `Failed` com marca fora do formato, com marca sem `ApaFound`, ou com `ApaFound` sem marca.

**Na tela Formatar**, a caixa **Apagar também o formato clássico do PS2** aparece em qualquer objetivo, só para o disco
que parou, com o mesmo nome. A tela esquece a recusa quando esse disco some de uma leitura da lista (também quando a
leitura falha) ou volta com outro nome, e depois de uma formatação que terminou ou que começou a gravar. A caixa se
desmarca ao trocar de disco, de objetivo ou ao reler a lista. Marcada, envia a marca da recusa; desmarcada, não envia
nada.

**Em Atualizar pendrive** não há caixa e nunca se envia marca: o `ClientFormatStep` troca o "o que fazer" da recusa por
"Nada foi apagado. Se quer mesmo começar do zero com este disco, use a tela Formatar…". O trabalho salvo volta para
"backup conferido", com o backup guardado: dá para clicar em Formatar de novo ou descartar
(`JobBackupTests.Declined_format_waits_with_backup_kept`, caso "formato clássico").

Riscos aceitos: a leitura do bloco 0 é a única prova; um disco clássico com o bloco 0 danificado não para. A marca cobre
só os primeiros 512 bytes: dois discos clássicos com o mesmo bloco 0 byte a byte valeriam pela mesma autorização (o
bloco 0 do APA tem soma de verificação, datas e nomes, então isso é improvável, não impossível).

## Quem formata

- exFAT, e FAT32 até 32 GiB em disco com setor de 4096: `MSFT_Volume.Format` (rápido; `Force` só no exFAT com setor de 512,
  ver "A única etapa forçada"), conferindo `ReturnValue` e
  `ExtendedStatus`. Pedimos 10 minutos de limite (`InvokeMethodOptions.Timeout`), mas a chamada é síncrona e **provavelmente
  ignora esse limite** (não foi medido). Se o `Format` travar, o processo elevado trava junto; ver "Sem notícia", abaixo.
- FAT32 com setor de 512, de qualquer tamanho: `Fat32Writer`, pela alça do disco ([formato-fat32.md](formato-fat32.md)).
- Letra: tentamos devolver a que o pendrive tinha, se estiver livre; senão fica a que o Windows deu; se não houver
  nenhuma, usamos a primeira livre a partir de D. O Windows **lembra** a letra desse volume neste PC. Se o programa cair
  entre tirar uma letra e dar a outra, o pendrive pode ficar sem letra até alguém dar uma no Gerenciamento de Disco.

## O processo elevado

Código em `src/PS2Kit.App/Elevation`. O PS2 Kit roda sem direito de administrador. Só para formatar, ele abre **o mesmo
.exe** com `--formatar` e o Windows pergunta (UAC). Essa segunda cópia formata um disco e termina: não tem janela, não
mostra mensagem e não passa pela regra de "uma instância só".

1. **Antes da pergunta do Windows** (`FormatClient`): identidade do disco e `DiskPolicy`. Disco recusado ou pedido cancelado
   não chega a perguntar nada.
2. **O pedido** vai na linha de comando, num argumento só em Base64Url (nunca em arquivo temporário): versão, as 5 partes
   da identidade, o objetivo, o nome aleatório do pipe, um código aleatório de 256 bits e os caminhos protegidos. A leitura
   é rígida: campo a mais, a menos ou repetido, objetivo desconhecido, nome de pipe fora do padrão ou texto longo demais
   = sai com código 2 sem ler nem tocar em disco.
3. **O processo elevado** (`FormatWorker`) usa os construtores públicos (sem VHD) e refaz a sequência inteira. Os caminhos
   protegidos são a **soma** dos dele com os do pedido, porque o "Sim" pode ter sido dado com a senha de outra conta.
4. **A conversa** é por um pipe que só aceita o usuário atual, o grupo Administradores e o SYSTEM. A janela confere o
   número do processo que se conectou e o código aleatório; quem não passa é desligado. Se o Windows não disser um dos
   números de processo, vale só o código. Da janela para o processo elevado só existe "cancelar". Nada recebido pelo pipe
   muda o disco nem o objetivo. A conexão é anônima: quem estiver do outro lado não pode agir como o administrador.

5. **Um processo por disco:** depois de se conectar, o processo elevado reserva um mutex `Global\`, com o número do disco no
   nome, válido para todas as contas e sessões do PC. Se outro já tem a reserva, ou se não dá para conferir, ele recusa sem
   ler nem tocar no disco. Reserva deixada por um processo que morreu é assumida.
6. **Pasta atual:** as caixas de abrir arquivo podem deixar o programa "dentro" do pendrive, e isso conta como arquivo aberto
   e impede a nossa trava. A janela e o processo elevado vão para a pasta de sistema do Windows antes de começar.

O trabalho começa assim que o código aleatório é **escrito** no pipe, não quando a janela o aceita. Se a janela recusar ou
desistir nesse instante, a formatação segue até o fim e a janela mostra o aviso de incerteza.

Se a janela lê devagar, os andamentos parados na fila são trocados pelo mais novo da mesma etapa. Nenhuma etapa e nenhum
resultado final se perde, e a ordem é mantida.

Códigos de saída:

| Código | Significado |
|---|---|
| 0 | Formatado |
| 1 | Não formatado: falhou, foi cancelado ou houve erro inesperado (o log diz se chegou a apagar) |
| 2 | Pedido inválido; nada foi tocado |
| 3 | Não conseguiu falar com a janela; nada foi tocado |
| 4 | Outro processo já formata esse disco, ou não deu para conferir; este não tocou em nada |

Se o processo some sem resposta, o código aparece em "Detalhes"; o texto principal continua cauteloso.

### Se algo some no meio

- **A janela some ou trava depois que o processo começou:** ele vai até o fim, anota no log e sai. Fechar a janela **não**
  é cancelar.
- **Cancelar depois do "Sim":** o pedido é enviado e a janela espera a resposta. Só vale antes da tabela; se não deu tempo,
  a janela mostra o resultado verdadeiro.
- **O processo some sem resposta final:** até "Reservando o pendrive", a janela diz que não dá para ter certeza e manda
  conferir o pendrive; da tabela em diante, diz que o conteúdo se foi e manda formatar de novo. "Nada foi apagado" só
  aparece se o processo elevado disser, porque só ele olhou o disco com a reserva na mão.
- **O processo nem chegou a existir** (ou não conseguiu se preparar): o texto é "Esta tentativa não mexeu no pendrive". Ele não
  fala pelas anteriores. Se uma formatação desta sessão sumiu sem resposta, o texto diz que ela ainda pode estar gravando e
  manda esperar 15 minutos antes do resto; se o processo dela com certeza terminou, diz só que ela pode ter mexido no disco.
  Uma formatação boa do mesmo pendrive apaga esse aviso.
- **O processo não se conecta em 60 segundos:** a janela desiste com o mesmo aviso de incerteza. Ele **não é encerrado**,
  porque pode estar gravando; se ainda parece aberto, o texto manda esperar sem desconectar o pendrive.
- **Sem notícia:** depois da conexão a janela espera sem limite. Com 15 minutos sem nenhuma mensagem, contados do clique (a
  pergunta do Windows entra na conta), aparece "Sem notícia há X min", atualizado a cada 5, com o que fazer. A partir daí a
  janela pode ser fechada, depois de um Sim/Não (o padrão é Não) que avisa: fechar não cancela, e o pendrive pode ficar sem
  formatação válida. Qualquer mensagem nova tira o aviso e volta a recusar o fechamento. Nada é encerrado nem cancelado, e o
  resultado ainda é mostrado se chegar. São contados minutos de programa rodando, então PC suspenso não conta como silêncio.

Falha **antes** de o processo elevado existir (ao conferir o disco, ao criar o pipe ou ao começar a escutá-lo), de qualquer
tipo, sai como "esta tentativa não mexeu no pendrive" (`NotStarted`). Antes, uma exceção de tipo não previsto ao criar o pipe
chegava à tela como "ela ainda pode estar gravando: espere 15 minutos", por uma formatação que nunca começou (achado A-08).
O texto cauteloso da tela fica só para o que escapar depois de o processo elevado ter sido chamado.

### Riscos aceitos

- **Reserva do disco (mutex `Global\`):** um programa do mesmo usuário pode segurar esse nome e impedir a formatação. O efeito
  é só a recusa; não faz apagar nada.
- **Pasta solta que o usuário pode alterar:** outro programa do mesmo usuário pode trocar o `PS2 Kit.exe`, ou pôr uma DLL ao
  lado, e esperar o "Sim" do UAC. O mesmo vale para a pasta do log, em que o processo elevado escreve. O programa não é
  assinado, então o Windows mostra "Editor desconhecido". Pôr a pasta num lugar em que só administradores gravam fecha a
  troca do programa e das DLLs, **e só isso**.
- **Variáveis de ambiente do usuário continuam abertas, mesmo com a pasta protegida:** qualquer programa do mesmo usuário
  pode gravar em `HKCU\Environment`, e o processo elevado pode herdar. `DOTNET_STARTUP_HOOKS` é desligada por
  `StartupHookSupport=false` no projeto. O profiler (`CORECLR_ENABLE_PROFILING` com `CORECLR_PROFILER_PATH`) **não** é
  desligado por isso. Este item é conhecimento sobre o .NET e o Windows, não foi testado aqui; só foi conferido que o
  ajuste está no `runtimeconfig` gerado e no programa publicado.
- **O código aleatório está na linha de comando**, que outros programas do mesmo usuário podem conseguir ler. Por isso a
  conferência do número do processo vem antes. Ele também aparece em "Mostrar mais detalhes" do UAC e na auditoria de
  criação de processos (evento 4688), se ligada; serve para um pedido só e por pouco tempo.
- **Qualquer programa do usuário pode abrir o executável com `--formatar <pedido>` por conta própria.** O usuário vê só a
  pergunta do UAC em nome do PS2 Kit e, se aceitar, um disco USB/SD é formatado sem nenhuma tela do programa. O processo
  elevado só aceita disco USB/SD que não seja do Windows nem guarde o PS2 Kit, então o estrago máximo é um pendrive, cartão
  ou HD externo. As pastas do usuário (ver "Pastas do usuário") só protegem quando o pedido vem da janela.
- Rodar por `dotnet run` ou `dotnet PS2Kit.App.dll` pode não permitir formatar: se o programa em execução for o
  `dotnet.exe`, o PS2 Kit recusa com explicação.

## A tela "Formatar"

Código em `FormatViewModel`, `FormatItems` e `FormatView` (`src/PS2Kit.App`). A tela nunca abre disco: lê o catálogo fora da
thread da janela e entrega ao `FormatClient` a identidade **que foi mostrada**, sem procurar de novo por número ou letra.

### Lista

- Só pode ser escolhido o que a `DiskPolicy` aprova. O resto fica em "Discos que não podem ser formatados", com o motivo.
- Abrir a tela atualiza a lista. Leitura que termina depois de uma mais nova é descartada. Se a leitura falha, a lista fica
  vazia e a tela diz o que fazer.
- Nunca há mais de uma leitura da lista presa no Windows (`OneReadingCatalog`, o mesmo da tela Unidade): as seguintes esperam por
  ela, até 30 segundos no total, e então a tela diz que não conseguiu.
- Disco cujas partições não deram para ler (`PartitionsUnread`) aparece entre os recusados, com o motivo e o que fazer. Nunca
  pode ser escolhido, e durante a formatação conta como "ainda não está na lista".
- Volume que não deu para ler aparece como "não foi possível ler", nunca como vazio.

### Pastas do usuário

O disco que guarda a pasta de jogos de PS2 ou a de PS1 (Configurações), a pasta de ROMs do Super Nintendo, a pasta de
correções de PS1 (as duas desde 21/12/2026), ou a pasta de um backup do "Atualizar pendrive" que
ainda é necessário, **não pode ser formatado**. Quem guarda os jogos num HD externo
USB via esse HD na lista, ao lado do pendrive.

- **Quais pastas:** `UserDataFolders.Read` lê `dados\configuracoes.json` (as duas pastas de jogos) e `dados\backups.json`
  (`BackupRegistry.FoldersStillNeeded`: backup com trabalho em andamento, ou marcado como "algo não voltou para o
  pendrive"). Backup já devolvido e liberado para a limpeza não entra. A leitura é refeita a cada uso da lista.
- **Como vira recusa:** `ProtectedPaths.WithUserFolders` acha o volume de cada pasta e guarda a letra e o `\\?\Volume{...}\`
  em `UserRoots`, uma lista separada da do Windows e do PS2 Kit (`Roots`). A `DiskPolicy` só olha `UserRoots` depois de
  todas as outras regras, e o motivo é próprio: "Este disco guarda a sua pasta de jogos (ou um backup de pendrive que ainda
  não voltou). Se quer mesmo formatá-lo, troque a pasta nas Configurações antes."
- **Pasta que não dá para achar** (rede, caminho inválido, unidade desconectada, pasta apagada): é **ignorada**. É o contrário
  das pastas do Windows e do PS2 Kit, em que a dúvida recusa todos os discos: uma pasta de jogos fora do ar não pode travar a
  formatação de qualquer pendrive. Sem o volume, nem a letra entra, porque a letra pode ser de outro pendrive agora.
- **Onde vale:** na lista da tela Formatar, no "Atualizar pendrive" (`FindStickDiskAsync`) e no `FormatClient` antes da
  pergunta do Windows; os três recebem a mesma função, montada no `App.xaml.cs`. No pedido ao processo elevado vai a soma
  (`AllRoots`), e ele junta aos caminhos protegidos dele: a regra só **acrescenta** recusas, nunca libera um disco.
- **Caso normal do "Atualizar pendrive":** o backup fica em outra unidade (`BackupDrivePolicy` já recusa o próprio pendrive
  como destino), então o pendrive do trabalho continua podendo ser formatado.
- **O que não cobre:** o processo elevado aberto por conta própria por outro programa (ver "Riscos aceitos") não recebe as
  pastas do usuário, só as regras dele (USB/SD, fora do Windows e do PS2 Kit).

### Confirmação

- Digitar a letra mostrada (`G` ou `G:`, maiúscula ou minúscula), ou `APAGAR` se o disco não tem letra.
- Segunda marca ("Sei que tudo neste disco será apagado") quando alguma letra não é removível para o Windows, o disco não
  tem letra nem partição, algum volume não deu para ler, ou a soma ocupada passa de 64 GB. O limite é decimal
  (64.000.000.000 bytes), a leitura mais rígida.
- Trocar de disco ou de objetivo limpa tudo. Atualizar a lista também limpa, se mudou a identidade, um volume, o espaço
  ocupado ou a letra.
- Depois de uma parada no formato clássico do PS2, aparece a caixa **Apagar também o formato clássico do PS2** (ver
  "Disco no formato clássico do PS2"). Ela também se desmarca ao trocar de disco, de objetivo ou ao reler a lista.
- As contas do `FormatPlan` são feitas antes da pergunta do Windows.
- Enter não formata, nem na caixa de texto nem com o botão vermelho em foco (espaço e mouse funcionam).

### Durante e depois

- "Cancelar" existe só até antes da etapa da tabela, e a etapa nunca volta. Fechar a janela é recusado, também no teste de
  capacidade; a exceção é a formatação sem notícia (acima). O aviso na tela, e o texto de sucesso, mandam clicar em Cancelar se
  o Windows perguntar se deseja formatar o disco. Unidade e Jogos ficam bloqueadas; ler ou copiar jogos bloqueia Formatar.
- **"Não" no UAC, cancelamento, falha e sucesso:** o que foi digitado e a marca são sempre limpos. Em "Não" e cancelamento
  o disco e o objetivo continuam escolhidos, com uma linha discreta e sem caixa de erro.
- **Sucesso:** o texto vem do `ActualLayout` que o processo elevado leu de volta e comparou com o plano. Por isso
  `DiskFormatter.Run`, a mensagem `Ready` e `FormatOutcome.Ready` carregam esse resultado, não só a letra, e também o
  `LayoutId` da tabela lido **na mesma leitura** (`DiskReadBack`). A janela recusa uma mensagem `Ready` em que a letra não seja
  `X:\`, o cluster não seja positivo ou o `LayoutId` não tenha a forma `MBR:` + 8 dígitos (ou falte). As listas são
  atualizadas, e a tela avisa se o perfil ainda não foi conferido num console (`FormatProfile.ConfirmedOnConsole`, hoje
  `false` em todos).
- **Falha:** a lista da tela Formatar é limpa e nada é lido sozinho, porque o processo elevado ainda pode estar gravando. Se
  aquele disco era a unidade escolhida, a escolha é esquecida, e com ela os jogos que esperavam para ser adicionados. Só
  quando `DiskFailure.Untouched` garante que **esta tentativa** não gravou nada a escolha e os jogos ficam. Na dúvida, ele é `false`. Se uma tentativa anterior
  desta sessão pode ter mexido naquele pendrive (mesma série e mesmo tamanho), a escolha é esquecida mesmo com `Untouched`,
  "Não" no UAC ou cancelamento, até ele ser formatado com sucesso.
- A nova leitura da lista não faz parte do comando de formatar: se ela travar, o botão volta assim que outra leitura terminar.
  Erro ao avisar as outras telas nunca deixa a tela presa em "formatando".
- A caixa de falha mostra o texto do `DiskFailure` sem mudar nada. Se a área de transferência falhar, ela só avisa.

### Testar se é falsificado

- Só para o volume que esta sessão formatou: identidade inteira igual, com o `LayoutId` que o processo elevado leu de volta, um
  volume só, na letra devolvida, e disco ainda aprovado. A tela nunca aceita um `LayoutId` visto depois. Tudo é conferido de
  novo no clique.
- Sem esse `LayoutId`, a formatação continua valendo, o teste não é oferecido e a tela diz por quê.
- Se o disco parece ser o mesmo, mas o Windows ainda mostra a tabela antiga, o teste não é oferecido e a tela explica e manda
  clicar em "Atualizar lista".
- Só começa em volume sem arquivos. O `desktop.ini` que o Explorer cria em `$RECYCLE.BIN`, ou na pasta de um usuário dentro
  dela (`S-1-...`), não conta. Qualquer outro arquivo da lixeira conta, e nada da lixeira é apagado.
- Testa o volume, não o disco. `Cancelled` é olhado antes de `Genuine`. "Ruim" quer dizer falsificado **ou** com defeito.
  Teste sem veredito que se repete com só aquele pendrive ligado já é suspeito, e o texto diz isso.

### HD externo na tela Unidade

`DriveService` lista os removíveis e os fixos cujos discos são todos USB (tipo 7) e não são de sistema nem de boot. SATA, ATA e
NVMe nunca entram. Se o WMI falha, ficam só os removíveis. Uma consulta do WMI que não responde em 10 segundos conta como
falha. Nunca há mais de uma consulta presa: as seguintes esperam por ela, até o mesmo limite.

### Correções e aprendizados

- A propriedade `Format` do `MainViewModel` escondia a classe `Format`; virou `FormatPage`.
- O aviso de bloqueio ficava acima da página e tirava altura da tela Jogos; foi para a barra de cima, no lugar da unidade.
- Uma lista ligada à tela manda "nada selecionado" enquanto os itens são trocados. `_updatingList` ignora esse aviso.
- Um botão do WPF clica com Enter quando está em foco, mesmo sem `IsDefault`. Só `KeyboardNavigation.AcceptsReturn="False"` impede.
- `LiveSetting` sozinho não faz o leitor de tela falar: é preciso disparar `LiveRegionChanged`, e depois do layout (`LiveRegion`).
- **`new App()` num teste ou numa imagem fora da tela abre o programa:** o WPF chama `OnStartup` assim que o dispatcher roda,
  mesmo sem `Run()`. Isso mostra a janela e lista os discos do PC. Use `Ui` (em `tests/PS2Kit.App.Tests/Fakes`), que só lê os
  estilos do `App.xaml`. Também nunca chame `Close()` na `MainWindow` num teste: ela pode responder com uma caixa de mensagem.
- 30 + 30 GiB já passa de 64 GB decimais: teste de limite precisa dizer qual unidade usa.

## Log

Quem escreve é o processo elevado, e o lugar depende do que **ele** consegue gravar (`AppPaths.ResolveDefault` decide
tentando gravar):

- quase sempre `dados\log\discos.log`, ao lado do programa. Isso vale também numa pasta protegida, como `Arquivos de
  Programas`: ali a janela guarda os dados dela em `%LOCALAPPDATA%\PS2Kit`, mas o log da formatação fica ao lado do programa;
- só se nem o administrador conseguir gravar ali (mídia só leitura, por exemplo), em `%LOCALAPPDATA%\PS2Kit\log` **da conta
  que deu o "Sim"** ao UAC, que pode não ser a do usuário da janela.

Nenhum texto do programa cita hoje o caminho do log. Se um dia citar, o caminho tem de vir do processo elevado, não ser
calculado pela janela. Uma linha por evento. A série aparece só com os 4 últimos caracteres. No texto do resultado, a série e o
`UniqueId` só são trocados por `****` quando têm 6 caracteres ou mais: pendrive genérico com série "0" ou "AA" fazia o
código do erro virar `****x8****7****5` (achado A-05). Falha ao gravar o log não impede nem esconde o resultado.

## Testes

- `TableWriterTests`: ordem das gravações e parada em cada falha, num disco falso.
- `DiskFormatterTests`: ordem e textos, com discos falsos. `DiskNativeTests`: bytes das estruturas e decisões.
- `FormatClientTests` (projeto `PS2Kit.App.Tests`): pedido, mensagens, quem pode falar e cada momento em que um dos lados some.
- `FormatViewModelTests` e `DriveServiceTests`: a tela e a lista de unidades, só com discos falsos. `FormatViewTests`: os controles
  de verdade (Enter, foco, aviso ao leitor de tela) numa janela só de mensagens, que nunca aparece.
- `DiskDeviceReadOnlyTests`: compara as duas fontes nos discos deste PC, com alças sem direito de ler nem gravar. Fica
  ignorado no `dotnet test` comum. A pedido, no PowerShell (não precisa de administrador; não conecte nem tire pendrive
  durante o teste):
  `$env:PS2KIT_TESTE_DISCOS_LEITURA = '1'; dotnet test --filter DiskDeviceReadOnlyTests; Remove-Item Env:PS2KIT_TESTE_DISCOS_LEITURA`
- `VhdFormatTests`: a sequência inteira em VHDs criados pelo próprio teste. Fica ignorado no `dotnet test` comum. Para
  rodar, PowerShell **como administrador**:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<pasta do repositório>\scripts\testar-formatacao-vhd.ps1"
```

São os 11 cenários de sempre e mais dois de repetição: exFAT de 8 GB e FAT32 de 64 GB, 10 formatações seguidas cada, a primeira
sobre GPT com NTFS e as outras sobre o resultado anterior. Cada uma é conferida com um arquivo de teste; o `chkdsk` roda na
última. Se falhar, o resultado diz a rodada e, se forem até 3, os programas com o volume aberto. Uma recusa na trava
inicial não reprova se o disco estiver igual ao de antes (tabela, primeiro e último MiB, sistema de arquivos e arquivo de teste): ela
é anotada e a rodada é repetida, até 5 recusas por teste; a sexta reprova. Falha depois de apagar sempre reprova, e as 10
formatações têm de dar certo. A contagem e os programas citados aparecem no começo do resultado, mesmo quando passa. **Deixe abertos os programas
normais do PC**: é parte do teste. Duração esperada: de 10 a 20 minutos (estimativa, não medida).

Antes de começar, tire os pendrives e HDs externos; se o Windows perguntar se deseja formatar um disco, clique em
**Cancelar**. O resultado vai para `docs/medicoes/2026-12-formatacao-vhd-testes.md` e só é OK se todos os testes de VHD
passaram, sem nenhum ignorado. Se a janela for fechada no meio, o VHD se desanexa
sozinho; pode sobrar uma pasta `ps2kit-teste-vhd-...` na pasta temporária, que pode ser apagada.
Também pode sobrar `ps2kit-resultado-...` em `%TEMP%`; para apagar: `Remove-Item "$env:TEMP\ps2kit-resultado-*" -Recurse`.

Contra falha passageira, sem afrouxar nenhuma conferência: erro momentâneo do WMI conta como "o VHD ainda não está na lista"
(até 40 tentativas); o NTFS de preparação procura o volume de novo se o Windows o trocar, provando o VHD a cada vez; o `chkdsk`
roda até 3 vezes, com 5 segundos entre elas, e a última precisa dar 0 (toda saída fica no resultado).

### Diagnóstico do disco que já tinha volume montado

As primeiras execuções reais (02/12/2026) passaram em disco em branco e falharam em disco já usado. Um teste de diagnóstico, já
removido do código, mediu quem segurava o volume e comparou sequências. A decisão
está em "Por que o FAT32 vem antes da tabela".

## Limite de tamanho por objetivo

`FormatProfile.MaxDiskBytes` diz o maior disco de cada objetivo: 2 TB nos objetivos de pendrive e HD externo. A
`DiskPolicy` recebe o objetivo; sem objetivo, vale 2 TB. Os barramentos aceitos são os mesmos em todos (7, 12 e 13).

Todas as chamadas de `DiskPolicy.WhyNot` e o limite de cada uma:

| Onde | Limite |
|---|---|
| `FormatViewModel.RefreshAsync` (lista da tela) | o do objetivo escolhido; 2 TB sem objetivo |
| `FormatViewModel.FindFormatted` (teste de capacidade) | o do objetivo da formatação feita |
| `FormatClient.Prepare` (antes do UAC) | o do objetivo pedido |
| `DiskFormatter.Run` (processo elevado) | o do objetivo pedido |
| `ClientBackend` (Atualizar pendrive) | 2 TB, sempre |

A tela relê a lista quando o objetivo troca o limite ou o texto de recusa.

## O que NÃO foi verificado

- **A pergunta real do Windows (UAC) e o processo elevado de verdade:** os testes usam um lançador falso e os dois lados no
  mesmo processo, com pipe real. Falta conferir: "Sim", "Não", "Sim" com a senha de outra conta, e se o Windows entrega o
  número do processo elevado.
- **A tela numa janela de verdade:** foi vista só em imagens geradas fora da tela, com discos falsos. Faltam teclado, leitor de
  tela, WMI real e o teste de capacidade num pendrive.
- **`Force` no exFAT com outro programa comprovadamente segurando o volume:** não medido (ver o limite do teste em "A única etapa
  forçada"). Em pendrive, `Force` nunca rodou.
- **A sequência nova em pendrive:** em VHD passaram 13 de 13 em 03/12/2026, com o LibreHardwareMonitor fechado. Em pendrive, nada.
- **Só um pendrive de verdade responde:** o que o Windows mostra com a tabela vazia e se o GUID do volume se repete; se a mídia
  removível aceita apagar a tabela, criar o MBR e gravar o layout nessa ordem; se o adaptador USB aceita a descarga pela alça do
  disco (se não aceitar, a formatação para depois de apagar); a velocidade; o que acontece na alça
  quando o cartão é trocado (a marca só foi testada com disco falso); e se um FAT32 pequeno monta numa partição do tipo
  0x07 (exFAT).
- **Cartão trocado nos milissegundos entre a conferência e o `MSFT_Volume.Format`:** o caminho do volume pode ser o mesmo
  para o cartão novo, e a troca não seria percebida antes do `Format`. Não foi medido se uma alça só de consulta, mantida
  aberta durante o `Format`, perceberia a troca sem atrapalhar; por isso ela não é usada. No exFAT, `Force` piora este caso e o
  projeto aceitou o risco (ver "A única etapa forçada").
- Pendrive, cartão e HD externo de verdade; leitores de cartão com vários compartimentos.
- Pendrive sem tabela de partições (sistema de arquivos direto no setor 0): se as duas fontes descreverem a tabela de
  formas diferentes, o programa recusa sem apagar nada.
- Volume com BitLocker, trancado ou destrancado.
- Disco com setor de 4096 bytes.
- Unidade de rede mapeada só para o usuário não aparece para o processo elevado: ao escolher uma letra livre, pode haver
  coincidência.
- Leitura num PS2 e num PS3.
- `Size` do WMI igual ao tamanho do IOCTL num pendrive de verdade. Se forem diferentes, o programa recusa sem apagar nada.
- `UniqueId` igual antes e depois da tabela nova, num pendrive de verdade. Se mudar, a formatação para depois de apagar.
- Windows em ARM64.
- Letras criadas com `SUBST`.
- Conta comum (sem direito de administrador) lendo `MSFT_Partition`.
- Windows 10 e outras versões do Windows (só o build 26300 foi usado).
- Se o `InvokeMethod` síncrono respeita o limite de tempo, e o que acontece de verdade quando o `Format` trava.
- Se `SetThreadExecutionState` segura o PC acordado por horas: os testes usam um substituto.
