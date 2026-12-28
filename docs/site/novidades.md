# Novidades do PS2 Kit

## 0.19.0 — 28/12/2026 (versão de testes)

### Conferência em tudo o que vai para o pendrive
- A leitura de volta, que já valia para os jogos de PS2, agora vale também para os **apps**, o **kit do OPL**, os jogos
  de **PlayStation 1**, as **capas**, os jogos de **Super Nintendo**, os **temas**, as **configurações e trapaças** por
  jogo e o **memory card virtual** novo. Se o pendrive não guardou direito, o arquivo com defeito não fica lá e o
  programa diz o que fazer.
- Testado num pendrive de verdade de 64 GB. Só o jogo de PlayStation 1 ainda não foi testado em pendrive.
- **Dá para desligar:** em **Configurações** há a seção nova **Gravação**, com a caixa "Conferir o que foi gravado no
  pendrive (recomendado)". Vem marcada. Desmarcada, a gravação fica mais rápida, mas um pendrive que guardou o arquivo
  com defeito só aparece quando o jogo travar no PS2.

### Apps
- Quando o projeto de um app publica de novo **a mesma versão** que foi testada, o programa instala sem perguntar e
  avisa na mensagem. A pergunta continua quando a versão é outra.

### Jogos
- **Apagar jogo:** a pergunta agora avisa quando a configuração, as trapaças ou o memory card virtual do jogo ficam no
  pendrive, e diz que o **Limpar sobras…** tira.

### Super Nintendo
- A frase do catálogo de traduções foi corrigida: o programa **indica** a tradução e a página do grupo que a fez; o
  arquivo você baixa em **Abrir site** e aplica com **Tradução…**.

## 0.18.0 — 27/12/2026 (versão de testes)

### Super Nintendo na lista do OPL
- A aba **Apps** ganhou a seção **Super Nintendo**: você escolhe a pasta das suas ROMs e o programa põe cada jogo no
  pendrive como um item da lista de Apps do OPL, com nome e capa próprios. O emulador Snes9x é baixado da fonte na hora.
- **Só as suas ROMs:** o PS2 Kit não traz nem baixa jogo nenhum.
- **Capas:** o programa procura a capa de cada jogo sozinho, e o botão **Baixar capas que faltam** completa as que
  ficaram sem.
- **Tradução:** dá para aplicar um arquivo de tradução seu (`.ips` ou `.bps`) antes de gravar; a ROM original não é
  alterada.
- **Saves:** dá para copiar os saves do pendrive para o computador e pôr de volta.
- Num PS2 já vimos os jogos na lista e as capas. **Se cada jogo abre ainda não foi conferido**, e a seção avisa isso.

## 0.17.0 — 26/12/2026 (versão de testes)

### Conferência depois de gravar
- Ao pôr um jogo no pendrive (inteiro, em partes ou comprimido), o programa agora **lê o jogo de volta direto do
  pendrive** e compara com o que gravou. Se o pendrive não guardou direito, o jogo não fica lá e o programa diz o que
  fazer.
- A gravação demora mais, porque o jogo é lido uma vez a mais. Enquanto isso, a linha do jogo diz **Conferindo…**.
- Veio de um caso real: um jogo gravado sem nenhum erro tinha um trecho em branco e travava no PS2.

### Capas
- **Capa para os apps:** ao instalar um app pela aba **Apps**, o programa põe uma capa para ele aparecer com imagem na
  lista do OPL. O OPL e o Cheat Device usam o logo deles mesmos, baixado da fonte oficial na hora; os outros ganham uma
  capa com o nome. Uma capa que você já tenha posto nunca é trocada. Ainda não conferido num PS2.
- **Capas deitadas sem faixa preta:** a capa mais larga que o quadro do OPL fica com as sobras transparentes, mostrando
  o fundo do tema. Ainda não conferido num PS2.

### OPL
- **OPL de 23/12/2026 testado num PS2** (SCPH-90006), em português: o aviso de "versão testada saiu do ar" não aparece
  mais ao instalar o OPL e o idioma.
- **Kit do OPL:** o `LEIA-ME-ATUALIZAR.txt` explica o caso do console com chip e diz onde fica o wLaunchELF depois da
  atualização.

## 0.16.1 — 25/12/2026 (versão de testes)

### Acertos no inglês e no espanhol
- **Aba Apps:** a descrição e a fonte de cada app aparecem no idioma do programa. Antes ficavam em português.
- **Inglês:** o botão que atualiza um app chama-se **Update** (era "Refresh"), e os textos usam sempre "collection" e
  "USB drive".
- **Espanhol:** o subtítulo da janela cabe numa linha.
- **Programa em inglês:** ao instalar o OPL, a caixa do idioma português não aparece mais, e o **Kit do OPL** sai sem o
  arquivo de português, porque o OPL já abre em inglês.

### OPL em português
- Os avisos agora dizem o caminho certo no PS2 para trocar o idioma: **Configurações de Tela (Display Settings) > Idioma
  (Language)**.

## 0.16.0 — 23/12/2026 (versão de testes)

### Programa em inglês e em espanhol
- O PS2 Kit agora também fala **inglês** e **espanhol**. Num Windows em espanhol ele abre em espanhol; em português,
  continua em português; em qualquer outra língua, abre em inglês.
- Para trocar, use a caixa **Idioma / Language** em **Configurações > Sobre** e abra o programa de novo.
- Os textos em inglês e em espanhol foram traduzidos do português e ainda estão em revisão. Se achar algo estranho, avise.
- O pacote passa a levar também o `READ-ME.txt` (inglês) e o `LEEME.txt` (espanhol).

### OPL em espanhol
- Com o programa em espanhol, a opção de idioma da aba **Apps** e o **Kit do OPL** levam o idioma espanhol do OPL, do mesmo
  pacote oficial de onde já vinha o português. Em português e em inglês nada muda.

### Outras melhorias
- **Configurações mais curta:** as listas de créditos saíram da seção Sobre e abrem numa janela própria, pelo botão
  **Ver créditos**, ao lado de **Ver licenças**.
- **Leitor de tela:** as listas de idioma, de memory cards e de som do PS1 agora são lidas pelo nome.
- **Aviso de versão nova:** o botão **Ver o que mudou** abre a página Atualizar do site no idioma do programa.

## 0.15.0 — 21/12/2026 (versão de testes)

### Mais segurança
- **Converter no pendrive:** ao converter um jogo (ISO para ZSO, ZSO para ISO ou juntar as partes numa ISO), o programa
  confere o arquivo novo lendo direto do pendrive. Num pendrive falso ou com defeito, a conferência falha e o jogo original
  fica como estava.
- **Formatar:** antes de apagar, o programa lê o começo do disco. Se ele estiver no formato clássico do PS2 (o do HDLoader,
  que o Windows mostra como vazio mesmo cheio de jogos), a formatação para sem apagar nada. Quem quer mesmo começar do zero
  marca **Apagar também o formato clássico do PS2** na tela Formatar.
- **Formatar** deixa de oferecer o disco que guarda outras pastas suas que o programa usa, como já fazia com a pasta de jogos.
- **Downloads:** um servidor lento demais não segura mais o download para sempre, e as listas só valem quando vieram mesmo
  do endereço pedido.

### Conferir as cópias do acervo
- Em **Configurações**, **Conferir as cópias…** lê os jogos da pasta de jogos (PS2 e PS1) e diz quais são iguais ao disco
  original. Cópia diferente é normal em tradução ou mod, mas pode ser cópia com defeito. Na segunda vez, só os jogos novos
  ou mudados são lidos.
- **Baixar a lista com um clique:** o programa oferece baixar a lista dos jogos originais na hora. Só baixa quando você diz
  Sim. Quem já tem o arquivo da lista continua podendo escolhê-lo.
- A lista do **Atualizar pendrive** mostra o resultado em cada jogo.

### Jogos
- **Mais formatos:** a aba Jogos aceita `.cso` e ISO dentro de `.zip` ou `.7z`, lida direto do pacote, sem extrair no
  computador.
- **Opções de gravação mais simples:** duas perguntas no lugar das três caixas: **Como gravar o jogo** (inteiro, compactado
  ou em partes) e **Nome do arquivo**. O recomendado já vem marcado.
- **Recuperar jogos em partes:** partes `ul.…` que estão no pendrive mas sumiram da lista do OPL podem voltar pelo botão
  **Recuperar jogos…**. A lista antiga fica guardada no pendrive, e **Devolver o ul.cfg antigo…** desfaz.
- **Voltar para ISO…** junta um jogo em partes numa ISO conferida, e só então apaga as partes.
- **Apagar sobras** nunca apaga um jogo em partes inteiro.
- **Cópia mais rápida** em HD externo e pendrive bom. Num pendrive USB 2.0 comum não muda.
- **Tentar de novo só o que falhou:** depois de uma conversão com falhas, o programa pergunta se repete só os jogos que
  falharam.
- Com a janela estreita, os títulos e o código do jogo não são mais cortados.

### PlayStation 1
- **Configurar…** na aba Jogos vale também para jogo de PS1, com os modos do POPStarter. O arquivo original fica guardado
  como `CHEATS.TXT.bak` na primeira mudança.
- Jogo de PS1 em `.ccd` + `.img` é aceito, e `.cue` que aponta para um `.bin` com outro nome é corrigido na leitura.
- Cancelar no fim da gravação não deixa mais o jogo sem nome na lista do OPL.

### Memory cards do pendrive
- Botão **Memory cards…** na aba Jogos: lista os saves de cada memory card virtual do pendrive. **Exportar save…** guarda um
  save no computador (`.psu`) e **Levar para o PCSX2…** guarda uma cópia do cartão para o emulador. O cartão do pendrive só
  é lido.

### Capas
- **Traduções e mods de fãs:** quando um mod troca o código do disco, o programa descobre qual é o jogo original e usa as
  capas dele, e diz de onde a capa veio. Qualquer pessoa pode sugerir um mod pelo GitHub.
- **Escolher artes:** a imagem do computador aparece na prévia já como vai para o pendrive.

### Apps
- **wLaunchELF ISR** (lê pendrive em exFAT) e **NHDDL**, outra forma de abrir jogos do pendrive, com o Neutrino junto.
- As abas **Apps** e **Temas** não ficam mais com a lista vazia ao escolher a unidade.

### Atualizar pendrive
- **Seguir sem arrumar** agora vai para o passo 3 e desfaz as escolhas do passo 2.
- A pasta `KIT-OPL` que o próprio programa monta não aparece mais entre os arquivos para apagar.
- Depois de gravar pelas abas Jogos, Apps ou Temas, a aba lê o pendrive de novo sozinha.
- Frases e nomes longos da lista do acervo não saem mais cortados.

### Versão nova
- O botão **Ver o que mudou** do aviso de versão nova abre a página **Atualizar** do site do PS2 Kit, com o que mudou e
  como atualizar sem perder as configurações.

**Ainda não conferido num PS2:** as novidades de PS1, o NHDDL e a recuperação de jogos em partes foram testados só no
computador. Se algo der errado, avise.

## 0.14.1 — 14/12/2026 (versão de testes)

### Jogos que sumiam da lista do OPL
- Em pendrive exFAT, o programa gravava só o nome do jogo, e o OPL mais novo não mostra esses jogos. Agora o código vai sempre
  na frente do nome, como em `SLUS_210.59.Tekken 5.iso`.
- **Já tem um pendrive em exFAT feito com o programa?** Na aba **Jogos**, clique em **Padronizar nomes** para arrumar os jogos
  que já estão nele. Não precisa copiar nada de novo.
- **Verificar pendrive** agora avisa também dos jogos compactados (`.zso`) sem o código no nome.

## 0.14.0 — 14/12/2026 (versão de testes)

### Cheat de tela larga
- Em **Jogos → Cheats…**, o botão **Procurar cheat de tela larga** busca na internet o cheat que abre aquele jogo em 16:9. O
  programa mostra o que vai entrar, de quem é e se foi feito para a mesma edição do seu jogo. Só entra se você clicar em
  **Juntar à lista**.
- Suas cheats continuam lá, e a tela larga fica separada, para você ligar ou desligar no PS2.
- Os cheats são feitos pela comunidade e nem todo jogo tem. Cheat pode travar o jogo: se acontecer, é só desligar.

### Cheats mais seguros
- Ao salvar, o arquivo anterior fica guardado ao lado, com o final `.cht.bak`. Para voltar, use **Importar arquivo…**.

## 0.13.0 — 14/12/2026 (versão de testes)

### Aba nova: Temas
- Muda a aparência do OPL. A aba mostra os temas de PS2 do site ThemeLab PS, com imagem, autor e licença. Clique em **Pôr no
  pendrive**: o programa baixa, confere o arquivo e grava. Tema novo no site aparece sozinho na lista.
- Já tem um tema no computador? Use **Instalar de um zip…** ou **Instalar de uma pasta…**.
- Trocar ou remover não apaga nada: o tema que sai fica na pasta `TEMAS-GUARDADOS`, no próprio pendrive.

## 0.12.2 — 13/12/2026 (versão de testes)

### Capas que não apareciam no OPL
- O OPL novo só abre imagem PNG, e algumas capas eram gravadas em JPG. Agora o programa grava todas em PNG, já no tamanho
  certo e sem esticar.
- Para as capas que já estão no pendrive: em **Jogos → Verificar pendrive…**, clique em **Corrigir** na linha das artes que o
  OPL não mostra. O programa converte todas e guarda as originais na pasta `ARTES-ORIGINAIS`, no próprio pendrive.

## 0.12.1 — 13/12/2026 (versão de testes)

### Correção importante para jogos em partes
- Se a lista dos jogos em partes (o arquivo `ul.cfg`) sumisse do pendrive, o programa tratava esses jogos como sobras e
  oferecia apagá-los. Agora ele avisa que a lista sumiu, diz o que fazer e não oferece apagar.
- **Apagar sobras…** agora mostra quais jogos são e avisa que podem estar completos.
- **Limpar sobras…** não marca mais a capa, a configuração e os cheats desses jogos.
- No **Atualizar pendrive**, ao formatar guardando alguns jogos, esses arquivos já vêm marcados para guardar.

## 0.12.0 — 12/12/2026 (versão de testes)

### Aviso de versão nova
- Quando sair uma versão nova do PS2 Kit, uma faixa no alto da janela avisa. **Ver o que mudou** abre a página da versão
  no navegador; **Agora não** esconde a faixa até a próxima vez que o programa abrir.
- O programa só consulta o GitHub, no máximo uma vez por dia. Nada é baixado nem instalado sozinho, e dá para desligar em
  Configurações → Sobre.

### Jogos
- Botão **Converter vários…**: marque os jogos do pendrive e converta todos de uma vez, de ISO para ZSO (comprimido) ou
  de ZSO para ISO. O programa mostra quanto espaço precisa, e cada arquivo antigo só é apagado depois que o novo for
  conferido. No fim, um resumo diz quantos foram convertidos e quanto espaço o pendrive ganhou.
- Jogo que já está em ZSO agora pede só o espaço dele mesmo para ser copiado.

### Mensagens mais claras
- Pendrive cheio no meio da conversão, arquivo `.bin` incompleto e `.bin` sem o `.cue` agora dizem o que aconteceu e o que
  fazer.

## 0.11.0 — 11/12/2026 (versão de testes)

### Atualizar pendrive
- Botão **Ampliar lista** na escolha dos jogos: o Acervo ocupa a tela toda para mostrar mais jogos. A busca, os jogos
  marcados e a barra de espaço (usado e o que sobra) continuam à vista. **Voltar ao normal** desfaz.
- A caixa de busca mostra "Digite aqui para buscar" enquanto está vazia.

## 0.10.1 — 10/12/2026 (versão de testes)

### Verificar pendrive
- ISO com nome simples, como `Tekken 5.iso`, agora é avisada em qualquer formato de pendrive: as versões de testes
  mais novas do OPL não mostram esse jogo na lista. **Corrigir** troca o nome para `SLUS_205.52.Tekken 5.iso`, com o
  código lido de dentro do disco, e só depois de você confirmar.

## 0.10.0 — 09/12/2026 (versão de testes)

### Verificar pendrive
- Botão **Verificar pendrive…** na tela Jogos: confere se o pendrive está organizado como o OPL espera e explica cada
  problema em português simples — pastas faltando ou com nome errado, jogo de CD na pasta DVD (e o contrário), jogo
  fora da pasta, código errado no nome, nome longo demais, jogo repetido, artes com nome errado, jogos sem capa, jogos
  divididos com parte faltando e o formato do pendrive.
- Só lê: nada muda sem você pedir. Onde é seguro aparece **Corrigir** (criar pasta, renomear ou mover), que pergunta
  antes e nunca apaga nada.

## 0.9.0 — 06/12/2026 (versão de testes)

**Versão de testes.** Use com um pendrive que você possa apagar e avise o que não funcionar em
<https://github.com/SrCortez/ps2-kit/issues>.

Primeira versão. O PS2 Kit prepara o pendrive ou o HD externo do seu PS2 (e o pendrive do PS3) sem
você precisar de outros programas.

### Pendrive e formatação
- Formata o pendrive, o cartão ou o HD externo USB para o que você vai usar: PS2 com exFAT, PS2 com FAT32 ou PS3 com FAT32.
- Mostra o que será apagado e só segue depois que você digita a letra do disco. Nunca formata disco interno nem o
  disco do Windows.
- Testa se o pendrive é falsificado (que diz ter mais espaço do que tem), antes de você colocar os jogos.

### Jogos
- Arraste as ISOs (ou uma pasta) para a janela: o programa dá o nome certo para o OPL, diz se é CD ou DVD e avisa o que
  está errado e como resolver.
- Copia com segurança: se algo falhar no meio, não deixa arquivo pela metade. Mostra a velocidade e o tempo que falta.
- Para o OPL antigo, parte o jogo em pedaços de 1 GB.
- Baixa as artes (capa, verso, lombada, ícone, logo, telas e fundo) e deixa você escolher outra, ou usar uma imagem sua.
- Organiza os nomes do acervo no computador (renomear, com desfazer) e limpa as sobras de jogos que já saíram do pendrive.

### Jogos de PS1
- Põe jogos de PS1 no pendrive para abrir pelo POPStarter, com os arquivos que ele precisa baixados na hora.
- Aceita o jogo em .cue com os .bin, em .zip ou em .vcd já pronto.

### Apps
- Instala e atualiza no pendrive o OPL, o wLaunchELF e o Cheat Device, sempre da fonte oficial (o OPL e o wLaunchELF na versão testada com o PS2 Kit, ou na mais nova se você escolher nas Configurações; o Cheat Device numa versão conferida)
- Se a versão testada não estiver mais disponível na fonte, o programa avisa e pergunta se pode instalar a mais nova; sem o seu "sim", nada é gravado..
- Mostra a versão que está no pendrive e a que está disponível.

### Pendrive de quem já tem jogos
- Aba **Atualizar pendrive**: lê o que já está no pendrive, corrige nomes, deixa você tirar, manter ou pôr jogos e
  confere tudo antes de fazer. Faz um backup antes de mexer.

### Configuração de cada jogo, cartão de memória e cheats
- Janela **Configurar jogo**: modo de leitura, vídeo, informações do jogo e o que mais o OPL aceita por jogo.
- Cria cartões de memória virtuais (VMC) e mostra quais já estão no pendrive.
- Edita os cheats de cada jogo e converte configurações antigas do OPL.

### ZSO e disco
- Grava jogos como ZSO (ocupa menos espaço) e converte entre ISO e ZSO, no pendrive.
- Cria ISO ou ZSO direto do disco de um jogo de PS2, pelo leitor de CD/DVD do computador (jogos de PS1 não são lidos do disco).

### Interface
- Barras de progresso com velocidade, tempo que falta, botão Cancelar e a barra de tarefas do Windows acompanhando.
- Quando algo dá errado, uma janela única diz o que houve, o que está a salvo e o que fazer. Os detalhes ficam num
  registro e podem ser copiados.
- Telas vazias dizem o que fazer; botões desligados explicam o porquê; teclas de atalho (F5, Ctrl+O).
- Preparado para o tema de Alto Contraste do Windows e para telas pequenas, com escala de 125% e 150%.

### Sobre
- Em Configurações, a seção **Sobre** mostra a versão, de onde vêm os arquivos que o programa baixa (quem é o dono e
  qual a licença) e o que vem junto com ele.
- **Ver licenças** abre o texto completo das licenças, com botão Copiar. Há botões para abrir a pasta de dados e a pasta
  do registro de erros.
