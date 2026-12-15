# Novidades do PS2 Kit

## 0.14.1 — 14/12/2026 (versão de testes)

### Jogos que sumiam da lista do OPL
- Em pendrive exFAT, o programa gravava só o nome do jogo, e o OPL mais novo não mostra esses jogos. Agora o código vai sempre
  na frente do nome, como em `SLUS_210.59.Tekken 5.iso`.
- **Já tem um pendrive em exFAT feito com o programa?** Na aba **Jogos**, clique em **Padronizar nomes** para arrumar os jogos
  que já estão nele. Não precisa copiar nada de novo.
- **Verificar pendrive** agora avisa também dos jogos compactados (`.zso`) sem o código no nome.
- Conferido no OPL dentro de um emulador. Ainda não conferido num PS2 de verdade.

## 0.14.0 — 14/12/2026 (versão de testes)

### Cheat de tela larga
- Em **Jogos → Cheats…**, o botão **Procurar cheat de tela larga** busca na internet o cheat que abre aquele jogo em 16:9. O
  programa mostra o que vai entrar, de quem é e se foi feito para a mesma edição do seu jogo. Só entra se você clicar em
  **Juntar à lista**.
- Suas cheats continuam lá, e a tela larga fica separada, para você ligar ou desligar no PS2.
- Os cheats são feitos pela comunidade e nem todo jogo tem. Cheat pode travar o jogo: se acontecer, é só desligar.
- Ainda não conferido num PS2 de verdade.

### Cheats mais seguros
- Ao salvar, o arquivo anterior fica guardado ao lado, com o final `.cht.bak`. Para voltar, use **Importar arquivo…**.

## 0.13.0 — 14/12/2026 (versão de testes)

### Aba nova: Temas
- Muda a aparência do OPL. A aba mostra os temas de PS2 do site ThemeLab PS, com imagem, autor e licença. Clique em **Pôr no
  pendrive**: o programa baixa, confere o arquivo e grava. Tema novo no site aparece sozinho na lista.
- Já tem um tema no computador? Use **Instalar de um zip…** ou **Instalar de uma pasta…**.
- Trocar ou remover não apaga nada: o tema que sai fica na pasta `TEMAS-GUARDADOS`, no próprio pendrive.
- Os temas ainda não foram conferidos num PS2 de verdade.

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

**Versão de testes.** A formatação, a cópia de jogos e a instalação dos apps foram conferidas num pendrive de verdade,
mas nada foi aberto ainda num PS2 ou PS3. Use com um pendrive que você possa apagar e avise o que não funcionar em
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
