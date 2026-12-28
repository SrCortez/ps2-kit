# Changelog do PS2 Kit

Todas as mudanças de cada versão, a mais nova primeiro. A lista completa, com mais detalhes para quem usa o
programa, fica em [docs/site/novidades.md](docs/site/novidades.md).

O número da versão fica num lugar só: `Directory.Build.props`. A tela **Sobre** (em Configurações) mostra esse número.

## [0.19.0] — 2026-12-28 (versão de testes)

- **Conferência em tudo o que vai para o pendrive:** a leitura de volta, que já valia para os jogos de PS2, agora vale
  também para os apps, o kit do memory card, os jogos de PlayStation 1, as capas e imagens, os jogos de Super Nintendo (o
  jogo, o emulador e os ajustes), os temas, as configurações e trapaças por jogo e o memory card virtual novo. Se o
  pendrive não guardou direito, o arquivo com defeito não fica lá e o programa avisa o que fazer. Testado num pendrive de
  verdade de 64 GB em 28/12: app, kit do memory card, capa, Super Nintendo, tema, configuração, trapaças e memory card
  virtual. Jogo de PlayStation 1 ainda não foi testado em pendrive.
- **Conferência pode ser desligada:** em Configurações há a seção nova **Gravação**, com a caixa "Conferir o que foi
  gravado no pendrive (recomendado)". Vem marcada. Desmarcada, o programa grava sem ler de volta: fica mais rápido, mas
  um pendrive que guardou o arquivo com defeito só aparece quando o jogo travar no PS2; o texto ao lado explica isso.
  Testado no pendrive de 64 GB com um jogo de 103 MB: marcada, 35 s e o jogo lido de volta; desmarcada, 22 s.
- **Apps, mesma versão publicada de novo:** quando a fonte só publica de novo a mesma versão que foi testada (mesmo
  número, arquivo recompilado), o programa instala sem perguntar e avisa na mensagem. A lista deixa de dizer "versão
  testada" nesse caso e diz que a versão foi publicada de novo. A pergunta continua quando a versão é outra.
- **Apagar jogo:** a pergunta agora avisa quando a configuração, as trapaças ou o memory card virtual do jogo ficam no
  pendrive, e aponta o "Limpar sobras…" para tirar.
- **Texto do catálogo de traduções corrigido (Super Nintendo):** a frase acima da caixa dizia que o programa baixava
  o arquivo. Hoje ele só indica a tradução e a página do grupo; a frase agora diz isso e aponta os dois botões.

## [0.18.0] — 2026-12-27 (versão de testes)

- **Super Nintendo à mostra:** a seção Super Nintendo da aba Apps, que só abria com `--super-nintendo`, agora aparece
  para todos. Ela põe as suas ROMs no pendrive, cada jogo como um item da lista de Apps do OPL, com nome e capa. Num PS2
  já vimos os jogos na lista e as capas; se cada jogo abre ainda não foi conferido, e a seção avisa isso. O catálogo de
  traduções continua fechado: por enquanto a tradução é só por arquivo seu.

## [0.17.0] — 2026-12-26 (versão de testes)

- **Conferência depois de gravar:** ao pôr um jogo no pendrive (inteiro, em partes ou comprimido), o programa agora lê o
  jogo de volta direto do pendrive e compara com o que gravou. Se o pendrive não guardou direito, o jogo não fica lá e
  o programa avisa o que fazer. A gravação demora mais (uma leitura a mais do jogo). Veio de um caso real: um jogo
  gravado sem nenhum erro tinha 2 MB em branco e travava no PS2.

- **Capa para os apps:** ao instalar um app pela aba Apps, o programa põe uma capa para ele aparecer com imagem na lista
  do OPL. O OPL e o Cheat Device usam o logo deles mesmos, baixado da fonte oficial na hora; os outros ganham uma capa
  com o nome. Uma capa que você já tenha posto nunca é trocada. Ainda não conferido num PS2.

- **Capas deitadas sem faixa preta:** capa mais larga que o quadro do OPL (as de Super Nintendo, por exemplo) agora fica
  com as sobras transparentes, mostrando o fundo do tema, em vez de duas faixas pretas. Ainda não conferido num PS2.

- **Lista de jogos:** enquanto o programa confere o que gravou, a linha do jogo diz "Conferindo…" (antes continuava
  em "Copiando…").

- **OPL de 23/12/2026 testado no PS2:** o aviso de "versão testada saiu do ar" não aparece mais ao instalar o OPL e o
  idioma. Essa versão rodou num PS2 (SCPH-90006), em português.

- **Kit do OPL:** o `LEIA-ME-ATUALIZAR.txt` agora explica o caso do console com chip (o OPL continua abrindo ao ligar ou
  com R1) e diz onde fica o wLaunchELF depois da atualização: na lista de apps do OPL, como "uLaunchelf".

## [0.16.1] — 2026-12-25 (versão de testes)

- **Aba Apps em inglês e em espanhol:** a descrição e a fonte de cada app aparecem no idioma do programa (antes
  ficavam em português).
- **Textos em inglês:** o botão que atualiza um app chama-se **Update** (era "Refresh"), e saíram as palavras "library"
  e "stick" que sobravam no lugar de "collection" e "USB drive".
- **Texto em espanhol:** o subtítulo da janela cabe numa linha ("Juegos y USB para PS2"), e três avisos diziam
  "la cuadro" em vez de "el cuadro".
- **Onde fica o idioma do OPL:** os avisos em português agora dizem o caminho certo no PS2, Configurações de Tela
  (Display Settings) > Idioma (Language), igual aos textos em inglês e em espanhol.
- **Programa em inglês:** a caixa "With the Portuguese language" não aparece mais ao instalar o OPL, e o kit do OPL
  para o memory card sai sem o arquivo de português, porque o OPL já abre em inglês.

## [0.16.0] — 2026-12-23 (versão de testes)

- **Programa em inglês e em espanhol:** o PS2 Kit agora também fala inglês e espanhol. Num Windows em espanhol ele abre
  em espanhol; em português, continua em português; em qualquer outra língua, abre em inglês. Para trocar, use a caixa
  **Idioma / Language** em Configurações > Sobre e abra o programa de novo. Os textos em inglês e em espanhol foram
  traduzidos do português e ainda estão em revisão. O pacote passa a levar também o `READ-ME.txt` (inglês) e o
  `LEEME.txt` (espanhol).
- **OPL em espanhol:** com o programa em espanhol, a opção de idioma da aba Apps e o Kit do OPL levam o idioma espanhol do
  OPL (do mesmo pacote oficial de onde já vinha o português). Em português e em inglês nada muda.
- **Leitor de tela:** as listas de idioma, de memory cards e de som do PS1 agora são lidas pelo nome, não por um código.
- **Configurações mais curta:** as listas de créditos (o que o programa baixa e as bibliotecas que vêm dentro dele) saíram
  da seção Sobre e agora abrem numa janela própria, pelo botão **Ver créditos**, ao lado de **Ver licenças**.
- **Aviso de versão nova no seu idioma:** o botão **Ver o que mudou** abre a página Atualizar do site em português, inglês
  ou espanhol, conforme o idioma do programa.

## [0.15.0] — 2026-12-21 (versão de testes)

- **Aviso de versão nova leva ao site:** o botão **Ver o que mudou** da faixa de versão nova agora abre a página
  **Atualizar** do site do PS2 Kit, com o que mudou, como atualizar sem perder as configurações e o download. Antes abria
  a página da versão no GitHub.
- **Converter no pendrive ficou mais seguro:** ao converter um jogo (ISO para ZSO, ZSO para ISO ou juntar as partes num
  ISO), o programa confere o arquivo novo lendo direto do pendrive, e não mais da memória do Windows. Num pendrive falso ou
  com defeito, a conferência agora falha e o jogo original fica como estava.
- **Formatar protege mais pastas suas:** um disco que guarda a pasta de ROMs do Super Nintendo ou a pasta de correções de
  PS1 deixa de ser oferecido na tela Formatar, como já acontecia com as pastas de jogos.
- **Super Nintendo com pasta grande abre rápido:** o programa guarda o que leu de cada ROM e só lê de novo as que mudaram.
  Trocar de pasta no meio de uma leitura para a leitura anterior na hora, e a seção não fica mais presa em "lendo".
- **Catálogo de traduções:** se a internet faltou na primeira consulta, o programa tenta de novo depois de cinco minutos,
  sem precisar fechar e abrir.
- **PlayStation 1:** cancelar no fim da gravação não deixa mais o jogo sem nome na lista do OPL.
- **Downloads:** um servidor lento demais deixa de segurar o download para sempre (depois de um minuto, precisa manter
  pelo menos 2 KB por segundo). A lista de títulos, a lista de originais e o cheat de tela larga só valem quando vieram
  mesmo do endereço pedido. A lista de títulos volta a se renovar quando o relógio do PC estava adiantado. A cópia guardada
  de um app não se perde mais se a troca de versão falhar no meio.
- **Mais leve:** a lista de originais é lida sem parar a janela, e reler o pendrive não abre de novo os jogos sem código
  no nome.
- **Super Nintendo com pasta grande:** com milhares de ROMs, a aba Apps travava a cada giro da roda do mouse. A lista de
  ROMs agora tem rolagem própria e desenha só as linhas à vista.
- **Atualizar pendrive:** na lista do acervo, a frase "Cópia diferente da do disco original…" e os nomes longos saíam
  cortados na borda. Agora quebram linha.
- **Baixar a lista com um clique (PS2, PS1 e Super Nintendo):** para conferir cópias, o programa agora oferece baixar a
  lista dos jogos originais na hora, do GitHub, onde o projeto libretro guarda uma cópia das listas do Redump e do
  No-Intro. Só baixa quando você diz Sim. Quem já tem o arquivo da lista continua podendo escolhê-lo. A janela **Conferir
  cópia** da aba Jogos ganhou o botão **Baixar a lista** no lugar de "Abrir o site do Redump".
- **Conferir as cópias de PS1:** o **Conferir as cópias…** das Configurações também confere os jogos da pasta de PS1, pela
  faixa de dados de cada disco (a que a lista registra). Jogo de PS1 em `.zip` ou `.vcd` não é comparado. A lista do
  **Atualizar pendrive** mostra o resultado também nos jogos de PS1.
- **Super Nintendo: Conferir com a lista…** compara cada ROM da pasta com a lista do No-Intro, sem ler as ROMs de novo, e
  mostra em Situação se é igual ao cartucho original ou diferente (normal em tradução ou hack).
- **Conferir as cópias do acervo:** em Configurações, **Conferir as cópias…** lê todos os jogos da pasta de jogos e compara
  cada um com a lista do Redump que você baixou (a mesma do "Conferir cópia" da aba Jogos). Diz quantos são iguais a uma
  cópia do disco original e dá o nome dos diferentes, que é normal em tradução ou mod, mas pode ser cópia com defeito. Só
  lê os arquivos. O resultado fica guardado: na segunda vez, só os jogos novos ou mudados são lidos, e Cancelar não perde o
  que já foi lido. A lista do **Atualizar pendrive** mostra em cada jogo o que foi achado. Jogos de CD continuam sem
  comparação.
- **Olhar também as subpastas:** a seção Super Nintendo e a pasta de jogos das Configurações ganharam essa opção, marcada
  por padrão. Desmarcada, só a pasta escolhida conta.
- **Verificar pendrive** diz que conta os jogos de PS2.
- **Correções prontas para jogos de PS1 (escondido até o teste num PS2):** na aba Jogos, com um jogo de PS1 escolhido,
  **Correções prontas…** copia para a pasta do jogo no pendrive os arquivos de correção (`PATCH`, `TROJAN` e linhas do
  `CHEATS.TXT`) de um pacote que você baixou. O PS2 Kit não traz nem baixa pacotes. O jogo é achado pelo código do disco
  ou pelo nome (aí você confere), a janela mostra tudo o que vai mudar antes, e **Desfazer correção** deixa a pasta como
  era. **Fica escondido** no programa publicado: só aparece aberto com `--correcoes-ps1`. Detalhes em
  [docs/correcoes-de-ps1.md](docs/correcoes-de-ps1.md).
- **Super Nintendo na lista de Apps do OPL (escondido até o teste num PS2):** a aba Apps ganhou uma seção que põe as
  suas ROMs de Super Nintendo no pendrive, cada jogo como um item da lista de Apps do OPL, com nome e capa próprios,
  tradução por arquivo IPS ou BPS que você já tenha, cópia dos saves para o computador e ajustes do emulador. O
  emulador é baixado da página do autor na hora (licença de uso não comercial). **Fica escondido** no programa
  publicado: só aparece aberto com `--super-nintendo`, até alguém conferir num PS2 que os jogos abrem. Detalhes em
  [docs/super-nintendo.md](docs/super-nintendo.md).
- **Traduções de Super Nintendo pelo catálogo (escondido junto com a seção acima):** a seção Super Nintendo reconhece a
  ROM e, quando o catálogo de traduções do PS2 Kit tem uma para ela, mostra o grupo e quanto está pronto. **Traduzir**
  baixa o arquivo direto da fonte do grupo, confere antes de usar e o escolhe como tradução do jogo; **Créditos** mostra
  quem fez, a versão, o site e o leia-me. Só é baixado o que o grupo autorizou; o resto abre o site do grupo. Sem
  internet, ou enquanto o catálogo não for publicado, nada muda: a tradução por arquivo continua como antes. **Fica
  escondido** enquanto a seção Super Nintendo estiver escondida.
- **Apps e Temas, listas vazias:** escolher a unidade com a aba **Apps** ou **Temas** aberta deixava as listas vazias, porque
  a aba Jogos lia o pendrive primeiro e a leitura delas se perdia. Agora elas esperam a vez e leem.
- **Capas para mods de fãs:** quando um mod ou tradução troca o código do disco e também o nome, o PS2 Kit consulta uma lista
  nossa para saber qual é o jogo original e usa as capas dele. A lista é atualizada pela internet, sem precisar de versão nova,
  e qualquer pessoa pode sugerir um mod pelo GitHub. A tela continua dizendo de onde a capa veio.
- **Capas feitas para mods de fãs:** um mod sem jogo original de PS2 (conversão de outro console, coleção) ou com capa
  própria pode ter artes feitas para ele, guardadas no repositório do projeto e apontadas pela mesma lista. Quando a base de
  artes não tem nada para o código do jogo, **Baixar capas que faltam**, adicionar jogo e **Atualizar pendrive** usam essas
  artes, e a tela diz "capas feitas para <mod>, por <autor>". O programa só usa a imagem se ela for exatamente a da lista.
  Ainda não há nenhuma arte na pasta: sem ela, nada muda.
- **Capas de jogos de outros consoles:** um mod de PS2 que é um jogo de outro console (um Super Mario 64 rodando no PS2) pode
  ter, na nossa lista, a capa desse jogo na base **libretro-thumbnails** (as capas do RetroArch). O PS2 Kit baixa só essa capa,
  na hora, e a põe em pé no tamanho do OPL; a tela diz "capa do jogo de <console> (<arquivo>), da base libretro-thumbnails".
  Sem linha na lista, nada muda. Na seção Super Nintendo (escondida), cada jogo gravado sem imagem escolhida ganha a capa da
  mesma base, e o botão novo **Baixar capas que faltam** faz o mesmo para os jogos que já estão no pendrive. A imagem que
  você escolhe sempre ganha, e uma capa que falha nunca desfaz o jogo gravado.
- **Jogos, opções de gravação mais simples:** no lugar das três caixas empilhadas há duas perguntas, cada uma com uma
  resposta só: **Como gravar o jogo** (inteiro, compactado ou em partes) e **Nome do arquivo** (com o código ou só o nome).
  O recomendado está marcado na própria opção, e a tela explica só a escolha feita.
- **Jogos, janela estreita:** o título **No pendrive**, o filtro **Mostrar** e o código do jogo não são mais cortados. Os
  botões passam para a linha de baixo, e **Exportar lista…** foi para a barra do alto da tela.
- **Atualizar pendrive:** o botão **Seguir sem arrumar** do passo 2 agora vai para o passo 3, como o nome diz (antes
  não mudava nada na tela), e desfaz todas as escolhas do passo 2: nomes, capas baixadas ou escolhidas à mão, qual
  cópia repetida fica e os arquivos marcados para apagar. Antes, um arquivo marcado para apagar continuava marcado.
- **Atualizar pendrive:** a pasta `KIT-OPL` que o próprio programa monta (botão **Montar Kit do OPL no pendrive…**)
  não aparece mais em "Arquivos que não são de jogo nem do OPL" para apagar. Ela entra com as pastas do OPL que dá
  para manter ao formatar. Uma pasta da pessoa com esse nome e outras coisas dentro continua aparecendo como antes.
- **Atualizar pendrive:** depois de gravar no pendrive pelas abas Jogos, Apps ou Temas, a aba volta ao passo 1
  lendo o pendrive de novo. Antes ela mostrava a leitura antiga (por exemplo, "0 jogos" e o espaço livre de antes)
  até a pessoa clicar em **Atualizar lista**. Do passo 2 em diante as outras abas continuam travadas, então a conta de
  espaço não fica velha.
- **Atualizar pendrive:** com uma coisa só para arrumar, a tela diz "Encontrei 1 coisa para arrumar:" (antes
  dizia "1 coisas").
- **Proteção nova ao formatar:** antes de apagar qualquer coisa, o programa lê o começo do disco. Se ele estiver no
  formato clássico do PS2 (o do HDLoader e do OPL no modo HDD, que o Windows mostra como vazio mesmo cheio de jogos e saves), a
  formatação para sem apagar nada. Na tela **Formatar**, aparece a caixa **Apagar também o formato clássico do PS2** para
  quem quer mesmo começar do zero; ela só vale para aquele mesmo disco, do jeito que ele estava quando o programa parou.
  Em **Atualizar pendrive** não há caixa: o texto diz que nada foi apagado e manda usar a tela Formatar. Não conseguir
  ler o começo do disco também para, sem apagar.
- **Textos de falha da formatação:** depois que a gravação começou, falam em "disco", e não só em "pendrive".
- **Formatar:** o motivo de recusa de disco com mais de 2 TB diz que o limite vale para pendrive e HD externo.
- **PS1 mais completo (Etapa 10):** **Configurar…** na aba Jogos passa a valer para jogo de PS1 e abre uma janela
  própria com os modos do POPStarter (som e cenas, imagem e abertura, e um campo com os outros comandos do arquivo). O
  programa muda o `CHEATS.TXT` de cada disco no lugar: o que foi escrito à mão continua igual, e só a linha da opção
  mexida muda. Na primeira mudança, o arquivo original fica como `CHEATS.TXT.bak`. Cada disco mantém os próprios
  comandos; o `POPS\CHEATS.TXT` geral nunca é mexido. Lê UTF-8, Latin-1 e UTF-16; a coluna **Config** marca o jogo de
  PS1 que tem o arquivo. **Cheats…** continua só para PS2. `.cue` que aponta para um `.bin` com outro nome ou com o
  caminho de outro computador é corrigido na leitura só quando o nome do arquivo prova a ligação (o mesmo nome do
  `.cue`, ou com "(Track N)"), na mesma pasta e sem mudar o `.cue`; a linha diz qual arquivo foi usado e, com dúvida,
  ensina o nome certo. Jogo de PS1 em **`.ccd` + `.img`** é aceito. `.zip` de PS1 trocado ou danificado depois da lista
  para com texto que diz o que fazer. A retomada depois de uma queda recupera as artes do jogo em `.zip`, o aviso de
  fragmentação e a lista de jogos sem capa. Ainda não testado num PS2.
- **Mais formatos de jogo (Etapa 9):** a aba Jogos aceita **`.cso`** (lido por dentro, como o `.zso`; vai para o pendrive
  como ISO, partes ou ZSO) e **ISO dentro de `.zip` ou `.7z`**, lida direto do pacote, sem extrair no computador; a linha
  do jogo diz isso. O pacote precisa ter uma ISO só; com senha, danificado ou com duas ISOs, o texto diz o que fazer.
  `.chd` e `.nrg` são recusados com o pedido de converter para ISO. Numa pasta, pacote sem ISO de PS2 não vira linha
  da lista; uma linha de aviso diz quantos ficaram de fora e o que fazer se algum for jogo de PS2. Arquivo de jogo
  trocado depois de entrar na lista é recusado na cópia, com o pedido de escolher de novo.
- **Conferir cópia com o Redump (Etapa 9):** a janela **Conferir cópia…** compara o MD5 com a lista do PlayStation 2 do
  Redump, se você escolher uma. O programa não baixa nada: o botão abre o site, você baixa a lista e escolhe o arquivo.
  Cópia fora da lista é explicada como normal em jogo traduzido ou modificado; jogo de CD não é comparado, porque a lista
  guarda CD em outro formato.
- **Mais apps na aba Apps (Etapa 8):** **wLaunchELF ISR**, a variante do gerenciador de arquivos que também lê pendrive
  em exFAT (fica em `APPS\wLaunchELF_ISR`, ao lado do wLaunchELF de sempre), e **NHDDL**, outra forma de abrir jogos do
  pendrive: o NHDDL mostra a lista e o Neutrino, que vai junto na mesma pasta, abre o jogo. A linha do NHDDL avisa que
  ele mostra só jogos em `.iso` inteiro. Tudo é baixado na hora e conferido pela soma; se um dos dois pacotes da NHDDL
  falha, nada vai para o pendrive. Ao remover o NHDDL, o programa pergunta se apaga também a pasta `nhddl` que ele cria
  na raiz do pendrive (Cancelar é o padrão). Ainda não testado num PS2.
- Arquivo de endereço fixo que sumiu da fonte agora diz para procurar uma versão mais nova do PS2 Kit, em vez de mandar
  tentar mais tarde.
- **Memory cards do pendrive (Etapa 7):** botão **Memory cards…** na aba Jogos, ao lado de **Verificar pendrive…**. A
  janela lista os saves de cada memory card virtual do pendrive (jogo, nome no cartão, tamanho, data, pasta), com o
  espaço livre do cartão. **Exportar save…** guarda um save num arquivo `.psu` no computador e **Levar para o PCSX2…**
  guarda uma cópia do cartão no formato do emulador PCSX2 (`.ps2`); nos dois o cartão do pendrive só é lido. Save com
  defeito aparece marcado e não é exportado.
- **Escolher artes (Etapa 4):** a imagem do computador aparece na prévia já como vai para o pendrive, e a legenda diz o
  que houve: `do computador, ajustada para 140 × 200`, com `(cortei as beiradas)` ou `(com faixas nas bordas)` quando
  for o caso. Imagem que não serve mostra o motivo no lugar da prévia e não é escolhida; a arte do pendrive continua.
- Para a medição das capas no PS2: `scripts\criar-artes-de-medicao.ps1` desenha as capas de teste numa pasta do
  computador, e `docs/medicoes/modelo-artes-no-ps2.md` é o modelo do resultado. A redução para 256 cores ficou pronta,
  mas o programa só passa a usá-la depois da medição; o que ele grava hoje não muda.
- **Recuperar jogos em partes (Etapa 3):** partes `ul.…` que estão no pendrive mas fora da lista `ul.cfg` (lista apagada,
  cópia interrompida) podem voltar pela tela Jogos, botão **Recuperar jogos…**, ou pelo Corrigir do **Verificar pendrive**.
  A janela mostra o que será gravado e como a lista vai ficar; o `ul.cfg` antigo fica guardado em `PS2KIT\ul` no pendrive e
  **Devolver o ul.cfg antigo…** desfaz. O programa descobre o nome pelas partes; sem acerto, renomeia as partes para o nome
  sugerido. Jogo com parte faltando (inclusive só a última, percebida pelo tamanho do disco) não é recuperado.
- **Verificar pendrive** acha mais problemas do `ul.cfg`: nome que não confere com as partes, quantidade de partes ou mídia
  errada, registro repetido ou sem partes; e em exFAT sugere voltar o jogo em partes para ISO.
- **Voltar para ISO…:** o botão "Converter ISO ↔ ZSO…" muda de nome com um jogo em partes escolhido e junta as partes numa
  ISO conferida por MD5; só então tira o jogo da lista e apaga as partes.
- **Apagar sobras** nunca apaga um jogo em partes inteiro: só sai o que não fecha um jogo, a pergunta conta só isso e diz
  quais jogos ficam. Com um conserto parado no meio, nada é apagado.
- **Devolver o ul.cfg antigo…** sempre tem saída para um conserto parado no meio, mesmo com o `ul.cfg` sumido ou mudado
  depois (aí o `ul.cfg` fica e cada jogo termina com todas as partes sob um nome só, e a tela diz).
- **Atualizar pendrive** não começa com um conserto da lista parado no meio (manda devolver antes), e no "Manter alguns" a
  pasta `PS2KIT` com as cópias do `ul.cfg` vem marcada para ficar.
- Nada da Etapa 3 foi conferido num PS2 nem num pendrive real; roteiro em `docs/testes/2026-12-17-conserto-do-ul.md`.

- **Cópia mais rápida em HD externo e pendrive bom:** o programa agora lê o pedaço seguinte do jogo enquanto grava o
  anterior (cópia de jogo, de backup, de partes do OPL antigo, de jogo de PS1, ao juntar partes e ao descomprimir ZSO).
  Num pendrive USB 2.0 comum não muda nada (medido: ~17 MB/s antes e depois), porque quem segura é a gravação no pendrive.
- **Capa para tradução que troca o código do disco:** quando a base de artes não tem o código do jogo (ex.: Battle Stadium
  D.O.N em português usa `MALL_026.04`), o programa procura o mesmo jogo pelo nome na lista de títulos e usa as capas do
  original, gravadas com o código do pendrive. Ele avisa de onde vieram. Vale para "Baixar capas que faltam", para a cópia
  de jogo novo e para o Atualizar pendrive. Ainda não aparece na janela de escolher artes (dois cliques no jogo).
- **Tentar de novo só o que falhou:** depois de uma conversão ISO ↔ ZSO com falhas, o programa pergunta se repete só os jogos
  que falharam. Na cópia, a tela diz que o botão "Adicionar ao pendrive" repete só os que não foram.
- **Textos:** o Verificar pendrive agora chama os botões pelo nome certo ("Baixar capas que faltam", aba Apps), e o leitor
  de tela lê o nome dos temas, das etapas e das escolhas de formatação em vez do nome interno do programa.

## [0.14.1] — 2026-12-14 (versão de testes)

- **Jogos que sumiam da lista do OPL em pendrive exFAT**: o programa gravava só o nome (`Tekken 5.iso`), e o OPL mais novo não
  mostra esses jogos. Agora o código vai sempre na frente (`SLUS_210.59.Tekken 5.iso`), em exFAT e em FAT32. Conferido no OPL
  dentro de um emulador, não num PS2.
- **Pendrive já montado:** use **Padronizar nomes** na aba Jogos, ou **Verificar pendrive**, para pôr o código nos jogos que
  estão sem. O Verificar pendrive agora avisa também dos jogos compactados (`.zso`) sem código.
- A opção de gravar sem o código continua na aba Jogos, desmarcada e com aviso.

## [0.14.0] — 2026-12-14 (versão de testes)

- **Cheat de tela larga** (janela Cheats): o botão **Procurar cheat de tela larga** busca na internet o cheat que abre aquele
  jogo em 16:9, mostra o que vai entrar e só junta à lista quando você manda. Avisa quando o cheat é de outra edição do jogo.
  Os cheats são da comunidade (coleção OPL-Widescreen-Cheats), com os créditos dos autores mantidos. Ainda não conferido num PS2.
- A tela larga entra separada da Mastercode, para dar para desligar no PS2. Ao importar ou colar um arquivo com as duas coisas
  juntas, o programa oferece separar.
- Salvar cheats guarda uma cópia do arquivo anterior (`.cht.bak`) e não apaga mais os comentários do arquivo.

## [0.13.0] — 2026-12-14 (versão de testes)

- **Temas do OPL** (aba nova): mostra os temas de PS2 do site ThemeLab PS com imagem, autor e licença, baixa o escolhido,
  confere o arquivo e põe no pendrive. Também instala um zip ou uma pasta que você já tem e remove temas. O tema que sai é
  guardado na pasta `TEMAS-GUARDADOS` do pendrive. Ainda não conferido num PS2.

## [0.12.2] — 2026-12-13 (versão de testes)

- **Capas que não apareciam**: o OPL novo (o que a aba Apps instala) só abre imagem PNG, e o programa ainda gravava em JPG
  as capas que vinham assim. Agora toda arte é gravada em PNG: a baixada, a do computador e a de uma pasta de artes.
- **Imagem do computador**: JPG, imagem grande demais ou em tons de cinza é ajustada ao tamanho daquela arte, sem esticar.
  A imagem original não é mudada.
- **Verificar pendrive** aponta as artes que o OPL novo não mostra, também as de PS1. **Corrigir** converte todas de uma vez e
  guarda as originais na pasta `ARTES-ORIGINAIS` do pendrive. Artes estragadas também são apontadas.

## [0.12.1] — 2026-12-13 (versão de testes)

- **Correção importante para jogos em partes**: quando o `ul.cfg` (a lista desses jogos) sumia ou ficava vazio, o programa
  chamava os jogos de "sobras de uma cópia interrompida" e oferecia apagá-los. Agora ele avisa que a lista sumiu, diz o que
  fazer e não oferece apagar.
- **Apagar sobras…**: só aparece quando a lista existe. A pergunta diz quais jogos são, que podem estar completos e que os
  arquivos não vão para a Lixeira.
- **Limpar sobras…** e **Verificar pendrive**: capa, configuração e cheat de um jogo em partes que está fora da lista não
  contam mais como sobra.
- **Atualizar pendrive**, com formatação: as partes de um jogo fora da lista já vêm marcadas para guardar.

## [0.12.0] — 2026-12-12 (versão de testes)

- **Aviso de versão nova**: ao abrir, o programa consulta a página de versões no GitHub (no máximo uma vez por dia) e,
  se houver versão mais nova, mostra uma faixa com **Ver o que mudou** (abre a página no navegador) e **Agora não**.
  Nada é baixado nem instalado. Vem ligado; desliga em Configurações → Sobre, e desligado não consulta nada.
- Tela Jogos: botão **Converter vários…**, que converte vários jogos do pendrive de ISO para ZSO ou de ZSO para ISO de
  uma vez. Mostra o espaço necessário, começa pelos menores, dá para cancelar, um erro não para os outros e no fim há um
  resumo com o espaço ganho.
- Erros mais claros: pendrive cheio no meio da conversão fala de espaço (antes mandava conferir se estava conectado);
  `.bin` cortado diz que o arquivo está incompleto; `.bin` com músicas e sem `.cue` pede o `.cue`; erros do `.cue` não
  falam mais de PS1 em jogo de PS2; o aviso de jogo fragmentado em ZSO não fala mais de "OPL antigo".
- Copiar um `.zso` como ZSO pede o espaço do arquivo, não o da ISO descomprimida.

## [0.11.0] — 2026-12-11 (versão de testes)

- Atualizar pendrive, passo 3: botão **Ampliar lista** ao lado da busca do Acervo. A lista ocupa a largura toda e
  esconde a escolha do modo e a coluna "No pendrive"; a busca, os "Marcados" e a barra de espaço continuam. **Voltar ao
  normal** desfaz, e sair do passo 3 também.
- A busca do Acervo mostra, apagado, "Digite aqui para buscar" enquanto está vazia.

## [0.10.1] — 2026-12-10 (versão de testes)

- Verificar pendrive avisa de ISO com nome simples (`Tekken 5.iso`) também em exFAT: as betas recentes do OPL
  (1.2 em diante) não mostram esse jogo. O botão Corrigir renomeia para `CÓDIGO.Nome.iso`, com o código lido do
  `SYSTEM.CNF` do próprio disco; se o disco não for lido ou o nome novo já existir, não renomeia.

## [0.10.0] — 2026-12-09 (versão de testes, não publicada)

- Novo botão **Verificar pendrive…** na tela Jogos: confere se o pendrive (ou a pasta de teste) está organizado como o
  OPL espera e explica cada problema em português simples, sem mudar nada. Olha as pastas (`DVD`, `CD`, `ART`, `CFG`,
  `VMC`, `CHT`, `THM`, `APPS`) faltando ou com nome errado, jogos fora do lugar (CD em `DVD` e o contrário, ISO na
  raiz ou em subpasta), arquivos que não são ISO, código errado ou faltando no nome, nome longo demais, jogo repetido,
  arquivo de 4 GB em FAT32, artes com nome fora do padrão ou sem jogo, jogos sem capa, `ul.cfg` estragado e jogos
  divididos com parte faltando ou cortada, e o formato do pendrive (NTFS, exFAT, tamanho do bloco do FAT32).
- Onde é seguro aparece **Corrigir** (criar pasta, renomear ou mover; nunca apaga nem sobrescreve), sempre perguntando
  antes.

## [0.9.0] — 2026-12-08 (versão de testes)

Primeira versão publicada, marcada como de testes: a formatação, a cópia de jogos e a instalação dos apps foram
conferidas num pendrive de verdade, mas nada foi aberto ainda num PS2 ou PS3.

- Formata pendrive, cartão ou HD externo USB para PS2 (exFAT ou FAT32) ou PS3 (FAT32), só depois de você digitar a
  letra do disco, e nunca mexe no disco do Windows. Testa se o pendrive é falsificado.
- Coloca jogos de PS2 (ISO ou ZSO) com o nome certo para o OPL, copiando com segurança, e parte em pedaços de 1 GB para
  o OPL antigo. Baixa as capas e as outras artes.
- Coloca jogos de PS1 para o POPStarter (.cue com .bin, .zip ou .vcd).
- Instala e atualiza o OPL, o wLaunchELF e o Cheat Device, sempre da fonte oficial.
- Aba **Atualizar pendrive** para quem já tem jogos, com backup antes de mexer.
- Configuração de cada jogo, cartões de memória virtuais (VMC) e cheats.
- Converte entre ISO e ZSO e cria a ISO direto do disco do jogo de PS2.
- Tela **Sobre** com a versão, a origem dos arquivos baixados e as licenças.
