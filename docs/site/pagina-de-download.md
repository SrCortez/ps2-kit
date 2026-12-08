# PS2 Kit — baixar

> **Versão de testes (0.9.0).** A formatação, a cópia de jogos e a instalação dos apps foram conferidas num pendrive de
> verdade, mas nada foi aberto ainda num PS2 ou PS3. Use com um pendrive que você possa apagar.

O PS2 Kit é um programa grátis para Windows que prepara o pendrive ou o HD externo do seu PS2 (e o pendrive do PS3):
formata para o que você vai usar, põe os jogos com o nome certo para o OPL, baixa as capas e as artes, parte a ISO para
o OPL antigo e instala ou atualiza os aplicativos do PS2.

## O que você precisa

- Windows 10 ou 11, de 64 bits.
- Nada a instalar: o programa vem numa pasta e já leva tudo o que precisa.

## Como abrir

1. Baixe o arquivo `PS2-Kit-<versão>-win-x64.zip`.
2. Clique com o botão direito no zip e escolha **Extrair tudo**, ou extraia como você costuma fazer.
3. Abra a pasta **PS2 Kit** e dê dois cliques em **PS2 Kit.exe**.

Não abra o programa de dentro do zip e não leve só o `.exe`: ele usa os outros arquivos da pasta. Para mudar de lugar,
feche o programa e mova a pasta inteira.

## Aviso do Windows (SmartScreen)

Na primeira vez, o Windows pode mostrar "O Windows protegeu o computador" ou "Editor desconhecido". Isso acontece porque
o programa não é assinado (assinar custa dinheiro e o PS2 Kit é grátis). Para abrir: clique em **Mais informações** e
depois em **Executar assim mesmo**. Para formatar um disco, o Windows também pede permissão de administrador e mostra
"Editor desconhecido": responda Sim só depois de clicar em "Apagar tudo e formatar".

## Como conferir se o download está inteiro

Junto com o zip há um arquivo com o mesmo nome terminado em `.sha256`. Ele guarda a soma SHA-256 do zip. Essa conferência
mostra que o download chegou inteiro, sem erro no caminho. Para conferir:

1. Abra o PowerShell na pasta onde está o zip.
2. Rode (troque pelo nome do seu arquivo):

   ```
   Get-FileHash .\PS2-Kit-<versão>-win-x64.zip -Algorithm SHA256
   ```

3. Compare o valor da coluna **Hash** com o texto do arquivo `.sha256`. Se as letras e os números forem iguais (pouco
   importa se maiúsculas ou minúsculas), o arquivo está inteiro. Se forem diferentes, apague o zip e baixe de novo.

A soma que vem ao lado do zip só mostra que o download está inteiro. Para saber também que o arquivo é o mesmo que o
autor publicou, compare o valor com a soma publicada na página de versões do PS2 Kit no GitHub:
<https://github.com/SrCortez/ps2-kit/releases>.

## O que o programa nunca faz

- Não traz jogo, BIOS, artes nem programa de PS2 de terceiro (OPL, wLaunchELF, Cheat Device) dentro dele. O que precisa (OPL, wLaunchELF, artes, lista de nomes,
  arquivos do POPStarter) é baixado da fonte registrada, na hora em que você pede.
- Nunca formata disco interno nem o disco do Windows: só pendrive, cartão e HD externo USB, e sempre depois de você
  confirmar.
- Não é atualizado sozinho: você baixa a versão nova aqui quando quiser.

## Aviso legal

O PS2 Kit não fornece jogos nem BIOS, e não diz onde consegui-los. Use o programa só com cópias dos jogos que você tem.
O autor não apoia a pirataria e não responde pelo uso que cada pessoa faz do programa. O programa é oferecido como
está, sem garantia de nenhum tipo: formatar apaga tudo o que está no disco escolhido, e conferir o disco antes de
confirmar é com você.

## Preço, anúncios e licenças

- É grátis e não tem anúncio dentro do programa.
- O arquivo **LICENCAS.txt**, dentro da pasta, tem os avisos de licença do que vem junto com o programa. Em
  **Configurações → Sobre** você vê de onde vêm os arquivos que o programa baixa, com o dono e a licença de cada um, e o
  botão **Ver licenças** mostra o texto completo.
- PlayStation, PS2 e PS3 são marcas da Sony Interactive Entertainment. O PS2 Kit é um projeto independente, sem ligação
  com a Sony nem com os autores do OPL, do wLaunchELF, do Cheat Device ou do POPStarter.

## O que mudou em cada versão

Veja [novidades.md](novidades.md).
