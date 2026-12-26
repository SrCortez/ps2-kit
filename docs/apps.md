# Apps, versões e Kit do OPL

Aba **Apps** do PS2 Kit, entre **Jogos** e **Formatar** na barra lateral.

## O que a aba faz

Usa o pendrive escolhido na barra de cima (a mesma caixa das abas Jogos e Atualizar pendrive).

**No pendrive.** Lista o que está em `APPS`: cada pasta com `title.cfg` vira uma linha com nome (`title=`), pasta,
arquivo (`boot=`) e situação:

| Situação | Quando |
|---|---|
| Atualizado | o `.ELF` do pendrive é a versão que o **Instalar** traz (a testada; ou a mais nova, se a caixa das Configurações estiver marcada) |
| Versão nova disponível (data → data) | é uma versão anterior à que o **Instalar** traz (uma que o PS2 Kit já baixou, ou a testada quando se pediu a mais nova e já saiu outra) |
| Mais nova que a versão testada (versão). Fica como está; Reinstalar, na lista abaixo, volta para a testada. | o pendrive tem uma versão que saiu **depois** da testada (instalada com a caixa "mais nova" marcada). Não é "desatualizado": o **Atualizar** fica apagado, com o motivo, para ninguém voltar versão sem querer |
| Não sei a versão | a soma do `.ELF` não bate com nenhuma versão conhecida (app instalado por outro programa); **Reinstalar** põe a atual |
| App seu | qualquer app que não é do catálogo |
| Só no conf_apps.cfg | linha do `conf_apps.cfg` (OPL antigo) apontando para fora de `APPS` |

Pastas de jogos de PS1 (o lançador `XX.<nome>.ELF` do POPStarter) **não** aparecem: são jogos e ficam na aba Jogos.
Botões por linha: **Atualizar** (só com versão nova) e **Remover…** (apaga a pasta em `APPS` e a linha do
`conf_apps.cfg`; confirmação de perigo, Cancelar é o padrão).

**Instalar.** Catálogo com uma linha por app e o botão **Instalar** (ou **Reinstalar**). A caixa **Com o idioma
português** (marcada) leva junto o idioma do OPL. Embaixo, **App do computador…** instala um `.ELF` qualquer (NES, SNES,
GBA…): pergunta o nome (o do arquivo vem preenchido; o botão da janela é **Instalar**), grava em
`APPS\<nome>\<arquivo>.ELF` com o `title.cfg` e só confere o cabeçalho ELF (`7F 45 4C 46`). O programa não guarda o
arquivo.

## De onde vem cada app

Nada é embutido no programa nem no repositório: o PS2 Kit baixa na hora, da fonte oficial, e confere tamanho e SHA-256
antes de gravar qualquer coisa no pendrive. A lista (endereços, nomes, tamanhos, somas) é o recurso
`src/PS2Kit.Core/Apps/apps-sources.json`.

| App | Fonte | Versão testada (a que o Instalar traz) | Licença | Vai para |
|---|---|---|---|---|
| Open PS2 Loader | `ps2homebrew/Open-PS2-Loader`, release `latest`: `OPNPS2LD.ELF` | 1.2.0 Beta 2271, de 03/12/2026 | AFL-3.0 | `APPS\OPL\OPNPS2LD.ELF` |
| Idioma português (Brasil) do OPL | mesma release: `OPNPS2LD-LANGS.7z` (abre com a SharpCompress), `lang_Portuguese_BR.lng` e `font_Portuguese_BR.ttf` | a do mesmo OPL | AFL-3.0 | `LNG\` na raiz |
| wLaunchELF | `ps2homebrew/wLaunchELF`, release `latest`: `BOOT.ELF` | de 03/12/2026 (o projeto não numera) | sem licença declarada no GitHub | `APPS\wLaunchELF\BOOT.ELF` |
| wLaunchELF ISR | `israpps/wLaunchELF_ISR`, release `latest`: `BOOT-EXFAT.ELF` (só a variante que lê exFAT) | de 14/01/2026 (o projeto não numera), 356.052 bytes | sem licença declarada no GitHub | `APPS\wLaunchELF_ISR\BOOT-EXFAT.ELF` |
| NHDDL | `pcm720/nhddl`, release `v1.2.2`: `nhddl-v1.2.2.zip` (só o `nhddl.elf`) | 1.2.2 (sempre fixa) | AFL-3.0 | `APPS\NHDDL\nhddl.elf` |
| Neutrino (vai junto com a NHDDL) | `ps2max32/neutrino`, mas baixado da release `v1.2.2` da NHDDL: `neutrino_v1.8.0-35-g7b6e14b.7z` (68 arquivos: `neutrino.elf`, `version.txt`, `config\*.toml`, `modules\*`) | 1.8.0-35 (sempre fixa) | AFL-3.0 | `APPS\NHDDL\` |
| Cheat Device | `root670/CheatDevicePS2`, release `v1.7.5` (`.zip`: `cheatdevice.elf`, `CheatDatabase.zip`, `CheatDevicePS2.ini`) | 1.7.5 (sempre fixa) | GPL-3.0 | `APPS\CheatDevice\` |

Nenhum deles é distribuído pelo PS2 Kit; o programa só baixa e grava no pendrive do próprio usuário.

Os cartões de avaliação dos três apps da Etapa 8 estão em `docs/cartoes-etapa-08.md`. O Apollo Save Tool, proposto no
mesmo desenho, ficou de fora: o mantenedor respondeu "ainda não" em 17/12/2026.

**wLaunchELF ISR e o R3Z.** O ISR entra como app à parte, ao lado do wLaunchELF de sempre (o Kit do OPL continua com o
`ps2homebrew/wLaunchELF`). Há um candidato mais novo, o `saildot4k/wLaunchELF_R3Z` (4.80, com português e exFAT;
cartão 🟡 de 15/12/2026 no registro de repositórios), à espera do teste no PS2. Se passar, **ele pode substituir o ISR**
no catálogo: troca de receita, nada mais. Por enquanto nada muda.

### Receita com pasta, pacote que vai junto e pasta que sobra (Etapa 8)

- **Nome com pasta.** Um nome de `Files` pode ter **uma** pasta: `config/system.toml`. Vale só o que
  `AppNames.CheckRecipePath` aceita (letras, números, `.`, `_`, `-`; separador `/`; sem `..`, sem parte vazia, sem
  terminar em ponto, sem nome reservado do Windows); um teste passa por todas as receitas. Nome **sem** `/` casa como
  sempre, pelo último nome, em qualquer pasta do pacote. Nome **com** `/` casa pelo caminho dentro do pacote (sem
  diferenciar maiúsculas), igual a ele ou dentro de outras pastas (`pacote/config/system.toml`); nenhum ou mais de um:
  erro. O destino vem **sempre** do nome da receita; o caminho de dentro do pacote só serve para comparar. A lista é
  exata: arquivo que não está nela nunca sai do pacote.
- **Pacote que vai junto (`With` e `Kind: "Part"`).** A NHDDL leva o Neutrino: a receita `nhddl` tem
  `"With": "neutrino"`, e a `neutrino` é `Part`, com a mesma `Folder` e sem `Boot`. Os dois são baixados e conferidos
  antes de qualquer gravação (se um falha, nada é gravado); o Neutrino é gravado primeiro e o `title.cfg` da NHDDL por
  último, para uma instalação cortada no meio não aparecer no OPL. Uma `Part` não aparece no catálogo e não se instala
  sozinha. O crédito na tela Sobre vai ao projeto escrito no `Source` da parte (`ps2max32/neutrino`), não ao
  repositório de onde ela é baixada.
- **Pasta que sobra (`Leftover`).** `"Leftover": { "Folder": "nhddl" }` é a pasta que o app cria na raiz do pendrive
  quando roda no PS2. Ao remover o app, se ela existe, uma segunda pergunta (Cancelar como padrão, botão "Apagar a
  pasta") oferece apagá-la. Só é apagada se o nome é um nome simples, fora das pastas do OPL e do PS2 Kit (`DVD`, `CD`,
  `APPS`, `ART`, `CFG`, `VMC`, `CHT`, `THM`, `POPS`, `LNG`, `KIT-OPL`), direto na raiz, e se ela não é um atalho, não tem
  atalho dentro e não tem nenhum `.elf` (com `.elf` é uma NHDDL montada à mão em `nhddl\`). Nesses casos a pergunta não
  aparece e o resultado diz só que a pasta continua lá. O campo para "pasta com dados da pessoa, nunca apagar"
  (`HoldsUserData`, pensado para o Apollo) **não** foi feito, porque nenhuma receita o usa.

### Como trocar a versão do par NHDDL e Neutrino

Os dois mudam **juntos**, numa versão nova do PS2 Kit (a situação "Versão nova disponível" vem só da soma do
`nhddl.elf`; trocar só o Neutrino não apareceria para a pessoa).

1. Na release nova da NHDDL, ler a nota: qual Neutrino ela pede e qual vem anexado.
2. Baixar os dois para uma pasta temporária **fora do repositório**, conferir tamanho e SHA-256 com o `digest` do
   GitHub e **só listar** o conteúdo (`tar -tf` do Windows abre `.7z`). Não executar nada.
3. Refazer a lista `Files` do `neutrino` com o que o pacote traz (todos os `config/*.toml`, todos os `modules/*`,
   `neutrino.elf`, `version.txt`; nunca `README.md` nem `udpfs_server/`), e trocar `Url`, `Asset`, `Size`, `Sha256`
   e `Version` das duas receitas. Conferir se o pacote ganhou uma pasta por fora (não atrapalha) ou nomes repetidos.
4. Ajustar `AppRecipesTests` (contagens e somas), rodar `dotnet test` e refazer o roteiro do console.

### Versão testada (padrão) e "a mais nova" (escolha)

**Padrão: versão testada.** Cada receita que tem `ReleaseApi` (OPL, idioma, wLaunchELF) traz também o campo `Tested`:
nome da versão, data, endereço, tamanho e SHA-256 **fixos dentro do programa**, da compilação que foi usada no teste
real num pendrive (dezembro de 2026). O **Instalar**, o **Atualizar** e o **Kit do OPL** usam essa receita fixa, pelo
mesmo caminho do Cheat Device:

- **não consultam a API do GitHub** (acaba também o limite de 60 consultas por hora nesse modo); abrir a aba Apps não
  faz pedido nenhum, e instalar uma versão testada que já está no cache deste computador também não;
- a soma conferida é a do programa, não a que o GitHub anuncia: um arquivo trocado na fonte (de propósito, por conta
  invadida ou por uma compilação nova) **não é instalado sem a pessoa ser avisada e dizer que quer**;
- a linha do catálogo mostra `Versão 1.2.0 Beta 2271 (de 03/12/2026) · versão testada`.

**Escolha: a mais nova.** Em **Configurações → Apps**, a caixa **"Instalar a versão mais nova do OPL e do wLaunchELF
(ainda não testada com o PS2 Kit)"** (`AppSettings.NewestApps`, desmarcada por padrão, também para arquivo de
configurações antigo sem o campo; grava na hora e a aba Apps lê a cada ação). Marcada, vale o comportamento de antes:
consulta a `.../releases/tags/latest` (**nunca** `/releases/latest`, que devolve a v1.1.0 velha), cache de 24 h, `ETag`,
e a soma esperada é a que o próprio GitHub informa para o arquivo publicado naquele momento. Essa soma garante que o
arquivo chegou inteiro, igual ao que o GitHub publicou; **não** garante que é uma versão boa: a tag `latest` desses
projetos é compilação contínua, e o que o projeto publicar é o que será instalado. O endereço de download que o
GitHub informa só é aceito se for `https` em `github.com` (ou num servidor `*.githubusercontent.com`).

**A versão testada não tem endereço que dure.** Os dois projetos só publicam compilações novas na tag `latest`, e
cada compilação **substitui** a anterior no mesmo endereço (`.../releases/download/latest/OPNPS2LD.ELF`). Os
lançamentos com tag de versão são velhos demais para servir: o último do OPL é o `v1.1.0` (09/2021, com outros nomes
de arquivo: `OPNPS2LD-v1.1.0.7z` e `OPNPS2LD-LANGUAGES-AND-FONTS-v1.1.0.7z`), e os do wLaunchELF são de 2017 e 2019 (o
de 2019 sem arquivo). Não existe um "OPL v1.2.0" publicado. Por isso a versão testada é reconhecida **pela soma**, não
pelo endereço:

- enquanto o projeto não publicar outra compilação, o endereço entrega o arquivo testado e tudo funciona;
- quem já baixou a versão testada neste computador continua instalando a testada do cache, sem internet e **sem
  pergunta**, mesmo depois de a fonte mudar;
- no dia em que o projeto publicar outra, o arquivo baixado não bate com a soma fixa (ou o endereço responde que o
  arquivo não existe mais). Nada é gravado, e o programa **avisa e pergunta**:

  > A versão testada do Open PS2 Loader (1.2.0 Beta 2271) não está mais disponível na fonte: o projeto publicou uma
  > versão mais nova no lugar. Quer instalar a mais nova? Ela ainda não foi testada com o PS2 Kit.

  - **Sim:** instala a mais nova pelo caminho da caixa "mais nova" (consulta, cache, as mesmas conferências), **só
    nesta instalação**. A configuração não muda: na próxima vez a pergunta volta. O resultado diz "É a versão mais
    nova que o projeto publicou, ainda não testada com o PS2 Kit." e a linha do pendrive passa a mostrar "Mais nova
    que a versão testada…". Só o app cuja versão testada sumiu troca: os outros da mesma operação continuam na testada.
  - **Não:** nada é gravado e a tela diz "Não instalei nada: o pendrive continua como estava. Para usar a versão
    testada, procure uma versão mais nova do PS2 Kit."
- a pergunta é **uma só por operação** e vale para **Instalar**, **Atualizar** e **Montar Kit do OPL**; no Kit ela cita
  todos os apps afetados ("As versões testadas destes apps não estão mais disponíveis na fonte… Open PS2 Loader (…),
  wLaunchELF (…). Quer instalar as mais novas?…"). O idioma do OPL não é citado à parte quando o próprio OPL já está
  na lista;
- **falha de rede não é "versão que sumiu"**: sem internet, tempo esgotado ou erro do servidor (por exemplo 503)
  continuam sendo erro de rede, com a mensagem de sempre, e a mais nova **não** é oferecida. Só contam o arquivo
  diferente do testado (tamanho ou soma) e as respostas 404/410 do endereço;
- outra versão que esteja no cache nunca entra no lugar da testada por conta própria.

Ou seja: cada versão publicada do PS2 Kit instala o OPL "testado" sem perguntar nada só até o projeto do OPL publicar
a compilação seguinte; depois disso, quem não tem a testada no cache vê a pergunta a cada instalação, até sair um
PS2 Kit com outra versão testada (ou marcar a caixa "mais nova", que instala sem perguntar).

**"Procurar versões novas" no padrão.** Não muda o que o Instalar traz. Consulta o GitHub (é o único pedido à API
nesse modo, e só pelo clique) e, se o arquivo publicado for outro que não o testado, avisa: "Saiu versão mais nova de:
Open PS2 Loader (…). O PS2 Kit continua instalando a versão testada; para instalar a mais nova, marque "Instalar a
versão mais nova do OPL e do wLaunchELF" em Configurações > Apps."

**Receita sem `Tested`.** Se uma receita com `ReleaseApi` ficar sem o campo, o PS2 Kit instala a mais nova e diz isso
no resultado ("O PS2 Kit ainda não tem uma versão testada deste app: instalei a mais nova que o projeto publicou."). Um
teste (`Every_recipe_that_asks_the_api_ships_with_a_tested_version_at_a_fixed_checksum`) impede que isso saia sem querer.

### Como trocar a versão testada (a cada versão nova do PS2 Kit)

1. Com a caixa "mais nova" **marcada**, instale o OPL (com o idioma), o wLaunchELF e monte o Kit num pendrive de teste,
   e faça o teste de verdade no PS2 (lista em "Testes num PS2").
2. Abra a pasta `dados\cache\apps` do programa. Cada app testado tem uma pasta `<id>\<versão>\` com um `versao.json`
   (`opl`, `opl-lang`, `wlaunchelf`). De cada um copie, para o `Tested` da receita de mesmo `Id` em
   `src/PS2Kit.Core/Apps/apps-sources.json`:
   - `Version` ← `Version` (tem de ser igual, letra por letra: é o nome da pasta do cache, e assim os dois modos
     dividem a mesma cópia);
   - `Date` ← `Date`;
   - `Sha256` ← `AssetSha256` (a soma do arquivo **baixado**: o `.ELF`, ou o `.7z` do idioma; não as somas de dentro);
   - `Size` ← o tamanho em bytes do arquivo baixado;
   - `Url` ← continua `https://github.com/<dono>/<repo>/releases/download/latest/<arquivo>`, com o mesmo nome do `Asset`.
3. Tamanho e soma, se precisar calcular à mão (baixe para uma pasta temporária, **nunca** para o repositório):
   `(Get-Item .\OPNPS2LD.ELF).Length` e `(Get-FileHash .\OPNPS2LD.ELF -Algorithm SHA256).Hash` no PowerShell. A página
   `https://github.com/<dono>/<repo>/releases/expanded_assets/latest` mostra a soma `sha256:` de cada arquivo sem gastar
   consulta da API. Confira que a soma calculada é a mesma do `versao.json`.
4. Atualize a coluna "Versão testada" da tabela acima, rode `dotnet test` e publique a versão nova do PS2 Kit.

O campo `Tested` só guarda endereço, tamanho, soma, nome e data: nada do OPL nem do wLaunchELF entra no repositório.
Cheat Device: a linha `boot1 =` do `CheatDevicePS2.ini` passa a apontar para `mass:APPS/OPL/OPNPS2LD.ELF`, para o
"iniciar" do Cheat Device abrir o OPL. O resto do `.ini` fica igual.

### Como um app é gravado

1. Baixa para o cache e confere tamanho e SHA-256 (a soma fixa da receita: versão testada e Cheat Device; ou, com a
   caixa "mais nova" marcada, o campo `digest` do GitHub). Arquivo que não confere é apagado e a mensagem diz o que
   fazer: com a soma do GitHub, tentar de novo em alguns minutos; com a soma fixa esperar não adianta: na versão
   testada o programa pergunta se pode instalar a mais nova (seção acima), e no Cheat Device diz que a fonte mudou o
   arquivo e que é preciso uma versão mais nova do PS2 Kit. O download para de ler assim que passa do tamanho anunciado (no
   máximo 64 MB), e desiste com "tempo esgotado" se a conexão ficar 30 s sem mandar nada (um download lento que
   continua chegando não é cortado).
2. Extrai **só os nomes da receita** (nome sem pasta: casando pelo nome do arquivo, ignorando a pasta; nome com pasta:
   pelo caminho, ver "Receita com pasta"), grava com o nome da receita (nunca o caminho do pacote), no máximo 64 MB por
   arquivo; `.ELF` confere `7F 45 4C 46`. O `.zip` que vem dentro do
   `.7z` do idioma é extraído com um nome fixo (`interno.zip`), nunca com o nome que está no pacote.
3. Grava no pendrive cada arquivo como `<nome>.part` e renomeia no fim. `title.cfg` em UTF-8 sem BOM:
   `title=<nome>` e `boot=<arquivo>`.
4. Se o pendrive tem `conf_apps.cfg` na raiz, acrescenta `<título>=mass0:/APPS/<pasta>/<arquivo>.ELF` quando ainda não
   existe; nunca muda nem apaga as outras linhas. Sem `conf_apps.cfg`, não cria.
5. Reinstalar troca os arquivos da receita e o `title.cfg`; arquivo que o usuário pôs na pasta fica.
6. **App do computador**: o nome do arquivo gravado no pendrive (e o `boot=`) é uma versão só com letras sem acento,
   números, `.`, `-` e `_` do nome escolhido (espaço e o resto viram `_`, até 32 caracteres antes da extensão, que se
   mantém); o título continua como foi digitado.

Sem internet: a versão testada que já está no cache é instalada normalmente (nem tenta a rede). Com a caixa "mais
nova" marcada, instala a mais recente do cache e diz "Sem internet: instalei a versão que já estava baixada". No padrão,
outra versão do cache **não** substitui a testada: sem ela no cache, a mensagem pede a internet (e não oferece a
mais nova: sem rede não dá para saber se a testada sumiu).

## Versões

- A versão no pendrive é descoberta pela **soma SHA-256 do `.ELF`**, comparada com as que o PS2 Kit conhece: a testada
  (a soma está na receita, então é reconhecida mesmo num computador que nunca a baixou), a da release atual (com a
  caixa "mais nova") e as que ele já baixou (cada pasta do cache tem um `versao.json` com nome da versão, data, somas e a soma
  do arquivo que o GitHub anunciou). **Só vale dentro da pasta da própria receita** (`APPS\OPL`, `APPS\wLaunchELF`,
  `APPS\CheatDevice`): o mesmo `.ELF` em outra pasta é "App seu", e assim o **Atualizar** sempre age na linha mostrada.
- A linha do catálogo mostra a versão que o **Instalar** traz (com a data quando o nome da versão não é a própria
  data) e, no padrão, "· versão testada"; a situação do que já está no pendrive fica na lista "No pendrive".
- **Mais nova que a testada.** No padrão, uma versão do cache com data posterior à da testada (ou sem data) conta como
  "mais nova", não como antiga: a linha do pendrive não oferece **Atualizar**. **Reinstalar**, no catálogo, põe a
  testada (a linha diz qual versão ele traz).
- Nome da versão: o nome do arquivo sem extensão quando traz a versão (`1.2.0 Beta 2271`), senão a data de publicação.
- **Consulta ao GitHub (só com a caixa "mais nova" marcada; no padrão, só o clique em "Procurar versões novas"):**
  quando a aba Apps abre, no máximo **uma vez por dia** por app; a resposta fica em
  `releases.json` com o `ETag` e a próxima consulta manda `If-None-Match` (resposta `304`: nada mudou, e nada é baixado
  de novo). Sem login: o limite do GitHub é de **60 consultas por hora** por internet, e a resposta `304` **conta**
  nesse limite (a documentação do GitHub só isenta o `304` de pedidos feitos com login, que o PS2 Kit não usa);
  `403`/`429` mostra "O GitHub limitou as consultas por
  agora. Tente daqui a uma hora." e segue com o que tem. O botão **Procurar versões novas** força a consulta.
  A consulta inteira tem **30 segundos**: numa rede que não responde, a aba mostra o que está guardado neste computador
  com o aviso de sem internet, em vez de ficar minutos esperando. Um `releases.json` (ou `versao.json`) ilegível, com
  campos vazios ou com endereço que não é do GitHub é ignorado, como se não existisse.
  O `ETag` é guardado e enviado do jeito que o servidor mandou, inclusive o prefixo fraco `W/`.
- **Tag `latest` reenviada:** o GitHub troca os arquivos da tag `latest` mantendo o mesmo endereço, e a resposta
  guardada vale 24 h. Se o arquivo baixado não bate com a soma guardada, o PS2 Kit consulta de novo (forçado, com o
  `ETag`; `304` quando nada mudou) e tenta mais uma vez com o que o GitHub diz agora; só se ainda não bater aparece
  "…não é o esperado…".
- **Configurações:** caixa "Instalar a versão mais nova do OPL e do wLaunchELF (ainda não testada com o PS2 Kit)"
  (desmarcada por padrão) com uma linha explicando a diferença, e, abaixo, "Procurar versões novas dos apps ao abrir a
  aba Apps" (ligada por padrão, também para arquivos de configuração antigos), que só fica acesa com a primeira
  marcada: com as versões testadas não há o que procurar ao abrir (`AppSettings.ChecksAppsOnOpen`). Desligada, a aba
  só lê o pendrive. Baixar nunca instala sozinho.

## Cache

Em `dados\cache\apps` (a pasta de cache do programa): `releases.json` e, por app, `<id>\<versão>\` com os arquivos
baixados e o `versao.json`. É só cópia local; apagar a pasta só obriga a baixar de novo.

- Um acerto de cache exige o mesmo nome de versão **e** a mesma soma do arquivo anunciado (o wLaunchELF usa a data
  como versão: dois lançamentos no mesmo dia são versões diferentes). Outra soma com o mesmo nome vai para outra pasta
  (`<versão>-<8 primeiros caracteres da soma>`); um `versao.json` antigo, sem a soma, baixa de novo uma vez.
- O pacote (`.zip`/`.7z`) é apagado depois de extraído: ficam só os arquivos da receita e o `versao.json`. Das versões
  além das duas mais novas de cada app sobra só o `versao.json` (ainda serve para "Versão nova disponível").

## Kit do OPL

Botão **Montar Kit do OPL no pendrive…**, para quem tem o PS2 desbloqueado e só precisa atualizar o OPL do memory
card. Grava na pasta `KIT-OPL` do pendrive:

- `KIT-OPL\BOOT\BOOT.ELF` (OPL) e `KIT-OPL\BOOT\BOOT2.ELF` (wLaunchELF);
- `KIT-OPL\OPL\lang_Portuguese_BR.lng`, `font_Portuguese_BR.ttf` e `conf_apps.cfg` com `uLaunchelf=mc0:/BOOT/BOOT2.ELF`;
- `KIT-OPL\LEIA-ME-ATUALIZAR.txt` (UTF-8 com BOM, quebras do Windows): abrir o wLaunchELF, entrar em `mass:/KIT-OPL/`,
  copiar `BOOT` e `OPL`, colar em `mc0:/` aceitando substituir, voltar e ligar o PS2 de novo. Avisa também que copiar
  `OPL` troca o `conf_apps.cfg` do memory card (a lista de apps do OPL). Desde 26/12/2026 diz também que em console com
  chip (que abre o `mc0:/BOOT/BOOT.ELF` ao ligar ou com R1) nada muda no jeito de abrir, e que o wLaunchELF fica na lista
  de apps do OPL como `uLaunchelf`; o atalho R2 é só de FreeMcBoot e PS2BBL. Saiu do teste do dono num PS2 com chip e OPL
  0.9.4 no memory card: sem gerenciador de arquivos acessível, ele precisou de um segundo memory card para copiar o kit.

Se `KIT-OPL` já existe, pergunta "Trocar o Kit do OPL que já está no pendrive?". O PC **nunca** escreve no memory card.
Sem ícones (`icon.sys`/`.icn`): não há fonte oficial.

## Travas entre abas

Enquanto a aba Apps grava ou lê, Formatar, Jogos, Atualizar pendrive e a caixa do pendrive ficam travados (a caixa
não troca de pendrive no meio de uma gravação). A aba Apps, por sua vez, fica travada com uma cópia ou ação do painel
na aba Jogos, uma formatação ou teste, o trabalho do Atualizar pendrive (ou o pendrive em uso nele) e a organização
do acervo; o aviso na tela diz o que esperar. Leitura e gravação que se sobrepõem (a caixa relê enquanto uma ação
termina) não soltam o "ocupado" antes da última.

## Decisões

As oito decisões tomadas na construção (ainda por conferir num PS2):

1. Aba própria **Apps**, não uma janela dentro da aba Jogos.
2. Idioma pt-BR vai para `LNG\` junto com o OPL (caixa marcada por padrão).
3. Versão descoberta pela soma do `.ELF`, sem arquivo extra no pendrive (app de outro programa aparece como "Não sei a
   versão").
4. Consulta ao GitHub só ao abrir a aba, uma vez por dia.
5. Kit do OPL dentro de `KIT-OPL\`, sem ícones.
6. Cheat Device com `boot1` apontando para o OPL do pendrive.
7. "App do computador" não guarda o arquivo.
8. No `conf_apps.cfg` do Kit, `mc0:/BOOT/BOOT2.ELF` em vez do `mass0:` do desenho geral (depois de copiado, o arquivo
   mora no memory card).

Outras escolhas:

- SharpCompress fixada em **0.50.12** (a 1.0.0 está retirada da lista do NuGet); só `SevenZipArchive` para ler.
  Licença MIT no `docs/portatil/LICENCAS.txt` (item 6).
- As caixas do Configurações gravam na hora (`AppSettings.CheckAppUpdates`, `AppSettings.NewestApps`).
- Versão testada reconhecida pela soma, no endereço da tag `latest` (07/12/2026): não há lançamento com tag de versão
  que sirva; ver "Versão testada (padrão) e a mais nova (escolha)".
- Janela do "App do computador" reaproveita a de renomear, mas mostra "Programa escolhido: <arquivo>" (nada está sendo
  renomeado) e o botão **Instalar**.
- Erro inesperado numa gravação não derruba o programa: a tela diz para conferir o pendrive e tentar de novo.

## Testes num PS2 (ainda por fazer)

Num pendrive real: instalar os três, abrir cada um pelo OPL (aba Apps do OPL), trocar o idioma do OPL para português,
abrir o Cheat Device e conferir se ele acha a base de cheats e se "iniciar" abre o OPL; montar o Kit do OPL e
atualizar um memory card de teste pelo wLaunchELF. Além disso: (1) olhar a aba Apps e a janela do "App do computador",
que nenhum teste automático abre com o visual real; (2) desligar a caixa nas Configurações e ver que a aba abre sem
consultar a internet; (3) instalar um app, tirar o pendrive no meio e ver a mensagem; (4) conferir se o PS2 mostra os
apps na ordem esperada com e sem `conf_apps.cfg`; (5) **exFAT** (aviso, não bloqueio): num pendrive em exFAT a linha do
Cheat Device mostra "No pendrive em exFAT o Cheat Device pode não achar a base de cheats; use um pendrive em FAT32 para
ele." (conferir se ele realmente acha a base em exFAT e em FAT32), e o resultado do Kit do OPL acrescenta que o
wLaunchELF usado para copiar precisa saber ler exFAT, ou usar um pendrive em FAT32 para o kit (conferir com o
wLaunchELF que está no memory card); (6) com a caixa "mais nova" marcada, depois de a tag `latest` do GitHub receber
arquivos novos, instalar o OPL e ver que instala sem a mensagem "não é o esperado"; (7) no padrão (caixa desmarcada):
ver "· versão testada" nas linhas do OPL e do wLaunchELF, instalar, e, quando o projeto do OPL publicar outra
compilação (num computador sem a testada no cache), ver a pergunta "Quer instalar a mais nova?": responder Não e ver
que nada mudou; responder Sim e ver a linha do pendrive dizer "Mais nova que a versão testada…" com o **Atualizar**
apagado, e a caixa das Configurações continuar desmarcada.

### Etapa 8: wLaunchELF ISR, NHDDL e Neutrino (ainda por fazer)

Roteiro completo em `docs/testes/2026-12-17-mais-apps.md`. Nada foi testado num PS2: (1) cada app abre pela lista de
apps do OPL e pelo wLaunchELF; (2) o wLaunchELF ISR abre num pendrive em exFAT e em FAT32 e copia um arquivo do
pendrive para o memory card; (3) a NHDDL abre de `APPS\NHDDL`, acha o Neutrino sem erro e lista os jogos de `DVD\` e
`CD\`; (4) o Neutrino abre um jogo de DVD em exFAT, um em FAT32 e um de CD (se der erro de configuração, testar o plano
B: `neutrino\` na raiz); (5) jogo em partes e `.zso` não aparecem na NHDDL (se aparecerem, corrigir o aviso); (6) ver
que pasta cada um criou na raiz, conferir o nome com a receita (`nhddl`) e remover pelo PS2 Kit.
