# O `CHEATS.TXT` do POPStarter

Como o PS2 Kit lê e grava o arquivo de configuração de um jogo de PS1. A tela que usa este arquivo está em
[config-vmc-cheats.md](config-vmc-cheats.md) ("Jogos de PS1"); o desenho, em
documento interno do projeto. Código: `src/PS2Kit.Core/Ps1/Ps1CheatsFile.cs`
(ler e montar) e `src/PS2Kit.Core/Ps1/Ps1CheatsStore.cs` (pastas, cópia `.bak` e gravação).

Marcas: **[lido]** conferido em fonte pública em 13/12/2026 · **[relato]** alguém disse, não conferido ·
**[não conferido]** ninguém mediu · **[decisão]** escolha do projeto.

**Nada disto foi testado num PS2.**

## Fontes

A wiki do autor do POPStarter saiu do ar. Foram lidas as cópias do Web Archive, em
`https://web.archive.org/web/<data>/https://bitbucket.org/ShaolinAssassin/popstarter-documentation-stuff/wiki/<página>`:

| Página | Data da cópia | O que diz |
|---|---|---|
| `cheat-engine` | 20170629113247 | O `CHEATS.TXT` fica na pasta do jogo dentro de `POPS`; linha ativa começa com `$`; um `CHEATS.TXT` direto em `POPS\` vale para todos os jogos [lido] |
| `special-cheats` | 20170626021721 | A lista de comandos; `$SAFEMODE` deve ficar sempre ligado [lido] |
| `compatibility` | 20170629151818 | Os modos `0x01` a `0x07`; 01, 02, 03 e 05 não podem ficar juntos [lido] |
| `vmc` | 20170629133617 | Cada disco lê o `CHEATS.TXT` da própria pasta [lido] |

Exemplo de arquivo com comentários `//` e `#` e comandos desligados sem o `$`: `POPS-Binaries/CHEATS.TXT` em
`https://github.com/GDX-X/PFS-BatchKit-Manager` [lido].

## Onde fica

- Um arquivo por disco: `POPS\<nome do VCD sem .VCD>\CHEATS.TXT` (por exemplo `POPS\D1_Jogo\` e `POPS\D2_Jogo\`).
  As opções da tela vão para o arquivo de **cada** disco; cada disco mantém as próprias outras linhas (ver "Discos
  diferentes").
- `POPS\CHEATS.TXT`, o geral, **nunca** é tocado. Se existe, a janela avisa que ele vale para todos os jogos.
- A pasta do disco precisa ficar logo abaixo de `POPS`; nome de VCD vazio ou estranho é recusado sem gravar nada.

## Formato

- Texto, uma linha por comando. Linha ativa começa com `$`. Sem `$`, a linha não faz nada no PS2; a janela conta essas
  linhas e avisa, sem impedir de salvar.
- O comando é a primeira palavra da linha, sem diferença entre maiúsculas e minúsculas.
- Fim de linha: arquivo novo sai em CRLF, sem BOM [decisão; se o POPStarter exige CRLF: não conferido]. Arquivo que
  já existia mantém, em cada disco, a codificação, a marca (BOM) e o fim de cada linha; linha nova usa o fim de linha
  que o arquivo já usa. Codificações lidas: UTF-8 (com ou sem BOM), UTF-16 com marca (FF FE ou FE FF, gravado de volta
  em UTF-16 com a mesma marca) e, se não for UTF-8 válido, Latin-1 (gravado de volta em Latin-1; se a pessoa digitar um
  caractere fora do Latin-1, o arquivo passa a UTF-8). Arquivo com byte zero (UTF-16 sem marca, UTF-32 ou algo que não
  é texto) é recusado: "O CHEATS.TXT deste jogo (pasta …) não está num formato de texto que eu entenda. Abra-o no Bloco
  de Notas, salve como UTF-8 e tente de novo; não mudei nada."
- Até 64 KB em **cada** disco, ao abrir e ao salvar. Maior é recusado: "O CHEATS.TXT deste jogo é grande demais para
  ser de configuração. Confira o arquivo na pasta POPS\<disco> do pendrive; não mudei nada."

## Os comandos da tela

| Na tela | Comando | Observação |
|---|---|---|
| Som e cenas: Faltam músicas ou vozes | `$COMPATIBILITY_0x01` | só um dos quatro desta parte [lido] |
| … e a opção acima estraga os vídeos | `$COMPATIBILITY_0x02` | |
| … e a primeira opção não bastou | `$COMPATIBILITY_0x03` | |
| Cenas com defeito no Resident Evil Director's Cut europeu | `$COMPATIBILITY_0x05` | |
| O jogo fica lento, pisca ou mostra falhas na imagem | `$COMPATIBILITY_0x04` | pode juntar com os outros |
| O jogo trava logo ao abrir | `$COMPATIBILITY_0x06` | |
| A imagem não aparece ou fica torta na TV por cabo componente ou HDMI | `$HDTVFIX` | não `$HDTV_FIX`, como dizia a pesquisa antiga [lido]; pode não funcionar em TV de tubo [lido] |
| Suavizar a imagem | `$SMOOTH` | |

Todo o resto (comentários, códigos de cheat, comandos que a tela não conhece) vai para **Outros comandos**, na ordem
em que estava.

## Como o arquivo é editado ao salvar (no lugar)

Decisão do mantenedor na revisão de 17/12/2026: o arquivo é **editado no lugar**, não remontado.

1. Linha que não muda de sentido sai **byte a byte igual**: espaços, maiúsculas, comentário depois do comando, linha em
   branco e o fim de linha dela. O fim do arquivo (com ou sem quebra de linha na última linha) é mantido.
2. Opção desligada: sai **só a linha dela** (inteira, com o comentário que estiver nela).
3. Opção ligada que não estava no arquivo: entra **logo depois do primeiro `$SAFEMODE`**, na ordem fixa (modo de som,
   `0x04`, `0x06`, `$HDTVFIX`, `$SMOOTH`). Sem `$SAFEMODE`, entra no começo, com um `$SAFEMODE` novo antes, porque o
   autor recomenda deixá-lo ligado [lido]. Quem o desligou de propósito (uma linha `SAFEMODE` sem `$`) é respeitado e não
   ganha outro [decisão]. Trocar o modo de som é desligar um e ligar outro: o novo vai para esse lugar fixo.
4. `$SAFEMODE` só é acrescentado quando entra uma opção nova ou o arquivo é novo; desligar uma opção ou mudar o campo
   livre nunca acrescenta.
5. Campo livre mudado: as linhas que continuam iguais (a maior sequência comum entre o antes e o depois) ficam como
   estavam; as novas usam o fim de linha do arquivo; os comandos da tela e o `$SAFEMODE` ficam logo depois da mesma linha
   do campo que seguiam.
6. Nada ligado e nenhuma linha com texto no campo: o arquivo é apagado ("Configuração do jogo de PS1 removida.").

Não deixa salvar: dois modos de som no arquivo (a janela abre sem escolha, até a pessoa escolher um), ou **qualquer**
comando da tela escrito no campo livre ("O comando {comando} já tem uma opção acima. Use a opção e apague a linha.").

## Discos diferentes

- As opções da tela são aplicadas ao arquivo de cada disco, editado no lugar; cada um mantém as próprias outras linhas.
- Se as outras linhas são iguais em todos os discos, o campo livre muda todos. Se são diferentes, o campo mostra e muda
  só as do disco 1, e a janela diz: "Os outros comandos dos discos deste jogo são diferentes: este campo mostra e muda só
  os do disco 1."
- Se as opções são diferentes entre os discos, a janela mostra as do disco 1 e avisa que, ao salvar uma mudança, as
  opções ficam iguais em todos.
- Salvar sem mudar nada não grava nada, mesmo com discos diferentes.

## Gravação

- Primeiro, para cada disco cujo arquivo vai mudar, guarda o arquivo como `CHEATS.TXT.bak` na mesma pasta, **só se
  ainda não existe**: o `.bak` guarda sempre o primeiro arquivo, o que a pessoa tinha antes de usar o programa. Se uma
  cópia falhar, os `.bak` criados nessa tentativa são removidos e nada muda em nenhum disco.
- Depois grava disco por disco, em `.part` trocado no fim. Se um disco falhar, a mensagem diz qual ("Gravei a
  configuração, menos no disco 2…"); se todos falharem, nada é dito como gravado.
- Disco que já está igual não é reescrito.
- Pendrive retirado no meio: o texto de sempre, de conectar o pendrive.

## O que ficou de fora, e por quê

- `$COMPATIBILITY_0x07`: inacabado e com defeito de cor [lido].
- 480p e posição da imagem: o próprio autor diz que dependem da TV [lido].
- `$CODECACHE_ADDON_0`: a maioria dos jogos para de funcionar com ele [lido].
- `$FAKELC` (jogos com LibCrypt, que o `.ccd` sem `.sub` pode precisar): o comando existe [lido], o efeito não foi
  conferido. Quem precisa escreve no campo livre.
- `WIDESCREEN`, `SCANLINES` e outros de versões novas: só [relato].
- Baixar correções prontas (`PATCH_x.BIN`, `TROJAN_x.BIN`): programas de terceiro, sem licença declarada.
- Editar o `POPS\CHEATS.TXT` geral.
