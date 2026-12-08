# Converter ZSO do acervo para ISO

O formato do ZSO está em
`docs/formato-zso.md`; o uso de ISO e ZSO no pendrive, em `docs/iso-zso.md`.

## O que faz

O acervo (a pasta de jogos do computador) só lê `.iso`. Um jogo que está só em `.zso` fica de fora de "Conferir cópia", "Atualizar
pendrive" e "Organizar nomes do acervo". Este recurso **cria a ISO a partir do ZSO**, na mesma pasta do acervo. O acervo
continua só com ISO e nenhuma outra tela muda.

## Passo a passo

Em **Configurações**, no cartão da pasta do acervo:

1. Abaixo dos botões de organizar aparece a linha "N jogos em ZSO no acervo." Contam só os `.zso` que ainda dá para
   converter: um `.zso` que já tem `Jogo.iso` (ou uma sobra `Jogo.iso.part`) ao lado não entra na conta. Sem nenhum, o
   botão **Converter ZSO para ISO…** fica desligado e a dica diz por quê. A contagem lê a pasta fora da thread da tela
   (o acervo pode estar num disco lento) e é refeita ao abrir Configurações e no fim de cada ação.
2. Clique em **Converter ZSO para ISO…**. A janela lista cada `.zso` com caixa marcada, o tamanho do ZSO e o da ISO.
   O que não dá para converter (já existe uma ISO com esse nome, ZSO inválido) vem desmarcado e trancado, com o motivo.
   O cabeçalho de cada `.zso` é conferido contra o arquivo já aqui: um ZSO estragado que declara um tamanho absurdo
   aparece como danificado, não como um jogo gigante que trava o botão por falta de espaço.
   Embaixo: o espaço que as ISOs marcadas precisam e o que o disco tem. Sem espaço, **Converter** fica desligado.
3. **Converter** faz um jogo por vez, com barra, tempo restante e **Cancelar**. A barra, o tempo restante e o botão
   da barra de tarefas mostram a **rodada inteira** (cada jogo conta duas vezes o tamanho da ISO: gravar e conferir),
   então não voltam para trás ao passar de uma etapa ou de um jogo para o outro. Cancelar apaga só o arquivo do jogo em
   curso; os que já terminaram ficam. Enquanto converte (ou organiza nomes), as telas Jogos, Apps, Formatar e Atualizar
   pendrive ficam esperando e dizem "Espere a conversão ou a organização do acervo terminar (tela Configurações)."
4. No fim, um resumo e a pergunta **"Mandar os .zso convertidos para a Lixeira?"** (só os que viraram ISO conferida).
5. **Desfazer a última conversão** manda para a Lixeira as ISOs criadas na última rodada. Se uma delas não está mais na
   pasta (por exemplo, renomeada por "Organizar nomes"), o resultado diz "Jogo.iso não está mais na pasta (talvez
   renomeada); nada a desfazer para este jogo." e a contagem do botão só conta as ISOs que ainda estão lá.
6. Se a conversão foi interrompida (queda de luz, programa fechado), sobra um arquivo `.part`: aparece a faixa
   "Ficaram sobras de uma conversão interrompida." com o botão **Apagar sobras** (com as mesmas travas das outras
   ações do acervo: recusado com trabalho do pendrive pendente, e as outras ações esperam enquanto ele roda).

## Regras

- **Nunca sobrescreve.** Se já existe `Jogo.iso`, aquele ZSO não é convertido.
- **Conferência por MD5.** A ISO é gravada como `Jogo.iso.part`, lida de volta, e o MD5 é comparado com o dos bytes que
  saíram do ZSO. Só se bater o arquivo ganha o nome `.iso`; se não bater, o `.part` é apagado e o jogo conta como falha.
- **O `.zso` nunca é apagado pelo programa.** Só vai para a Lixeira do Windows se você clicar para isso.
- **Desfazer só mexe no que o programa criou** e que continua igual (mesmo tamanho e mesma data). Se o `.zso` daquele
  jogo já foi para a Lixeira, a ISO fica e o programa pede para restaurar o `.zso` antes.
- Converter de novo substitui o "Desfazer" anterior (a janela avisa). A troca só acontece quando o **primeiro jogo da
  rodada nova termina**: se o programa cair antes, o "Desfazer" da rodada anterior continua valendo. Quando o
  "Desfazer" guardado é de **outra pasta de acervo** (ou não pôde ser lido), a janela também avisa, com texto próprio,
  antes de substituí-lo.
- **ISO que some logo depois de criada** (antivírus que põe em quarentena, por exemplo): é falha só daquele jogo, com a
  frase que manda conferir o antivírus; o `.zso` continua intacto e a rodada segue para os outros jogos.
- A pasta do acervo pode ser a raiz de uma unidade (`E:\`).
- **Um `.part` que não é do programa nunca é truncado nem apagado.** O `.iso.part` é criado com `CreateNew`: se outro
  arquivo com esse nome aparecer entre a conferência e a gravação, aquele jogo falha, o arquivo fica como estava e não
  entra nas "sobras" (o "Apagar sobras" só apaga o que o programa anotou). O programa só apaga um `.part` depois de
  ter ele mesmo aberto o arquivo nesta rodada, mesmo que apareça também uma `.iso` de outro programa. No pendrive a conversão continua gravando por
  cima da sobra dela mesma, como antes.
- Bloqueado enquanto há trabalho do "Atualizar pendrive" pendente ou no meio de um pendrive.

## Lixeira: por que uma chamada própria

O programa usa `SHFileOperation` com `ALLOWUNDO | NOCONFIRMATION | WANTNUKEWARNING` (`src/PS2Kit.App/Services/RecycleBin.cs`),
e não `FileSystem.DeleteFile(..., SendToRecycleBin)` do Visual Basic. Esse último, pedindo só o aviso de erros
(`OnlyErrorDialogs`), pode **apagar de vez** quando o Windows não consegue reciclar (disco de rede, arquivo maior que a
Lixeira): não pergunta e não avisa. Aqui: caminho de rede ou UNC é recusado antes de qualquer coisa, e o Windows avisa
antes de qualquer exclusão definitiva. Depois da chamada o programa confere que o arquivo saiu da pasta; qualquer dúvida
vira erro, o arquivo continua no acervo e a mensagem diz o que fazer (fechar o que usa o arquivo, ou mover à mão).
Essa mensagem da Lixeira (disco sem Lixeira, arquivo que continuou na pasta) chega ao resumo do jeito que a Lixeira
escreveu; só o "acesso negado" do Windows vira o texto geral "Feche os programas…". Quando o Windows pergunta "excluir
permanentemente?" e a resposta é **Não**, a frase é outra: "Você não confirmou; o arquivo continua na pasta."

**Na thread da tela, com dono.** O aviso "excluir permanentemente?" do Windows (`WANTNUKEWARNING`) só é confiável numa
thread STA e com uma janela dona: sem dono ele pode abrir atrás do programa, e numa thread do pool (MTA) o shell pode se
comportar mal. Por isso `RecycleBin` recebe de `App.xaml.cs` quem é a janela principal (`WindowInteropHelper`, procurada
na hora do uso) e, quando é chamada fora da thread da tela (o "Desfazer" roda fora dela), passa a chamada para a thread
da tela (`Application.Current.Dispatcher.Invoke`) e espera. Assim o aviso é modal sobre o programa. O Core continua sem
saber de tela: só conhece `IRecycleBin`.

## O limite da conferência

O MD5 **garante a gravação**: a ISO no disco é igual ao que o programa descomprimiu. **Não garante que o ZSO era bom**:
um ZSO feito de uma ISO ruim, ou corrompido de um jeito que ainda descomprime, gera uma ISO ruim com MD5 coerente.
Comparar a ISO com os hashes do Redump é uma avaliação separada, ainda não feita. Por isso o `.zso` fica no acervo e a
Lixeira é uma pergunta, não um passo automático.

## Regra do disco (ampliada em 06/12/2026)

A exceção de escrita em disco que não é USB/SD, dentro da pasta do acervo escolhida nas Configurações, agora é: **renomear
`.iso`** (05/12/2026) **e criar `.iso` a partir de um `.zso`** (06/12/2026), sem sobrescrever, conferida por MD5, com
desfazer; o `.zso` só vai para a Lixeira se você clicar. Formatar continua proibido fora de USB/SD.
