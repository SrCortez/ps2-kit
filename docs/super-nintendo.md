# Super Nintendo no OPL (Etapa 14)

> **À mostra desde 27/12/2026** (decisão do dono), a partir da 0.18.0. Num PS2 foram vistos os jogos na
> lista de Apps do OPL e as capas; se cada jogo abre ainda não foi conferido, e a seção avisa isso. Até a 0.17.0 a seção
> só aparece com `--super-nintendo` (`PendingFeatures.SuperNintendo`). Desligada, não há seção,
> botão nem comando; o emulador não aparece no catálogo da aba Apps nem nos créditos; e as pastas `APPS\SNES - …` de um
> pendrive aparecem como apps comuns, como antes.

Desenho: documento interno do projeto
(os desvios ficam no fim dele). Plano: documento interno do projeto.

## O que a pessoa vê

Na aba **Apps**, abaixo do catálogo, o cartão **Super Nintendo**:

- **ROMs do computador:** **Escolher pasta…** lê só o primeiro nível da pasta (`.sfc`, `.smc`, `.fig`, `.swc`, `.bin` e
  `.zip` com uma ROM dentro). A pasta fica guardada nas Configurações (`SnesFolder`) só para lembrar: o programa
  **nunca grava nada nela**. Cada linha tem caixa, nome no OPL (sugerido pelo nome do arquivo ou do cartucho), arquivo,
  tamanho, capa e situação. ROM com problema (grande demais, pequena demais, zip com nenhuma ou várias ROMs, zip
  danificado) fica sem caixa e diz o porquê.
- **Renomear…**, **Capa…** (imagem do computador) e **Tradução…** (patch `.ips` ou `.bps` do computador) só guardam
  a escolha; nada é gravado até **Gravar no pendrive**.
- **Modo simples:** só as ROMs, em `snes9x\roms`, para a lista do próprio emulador (para o OPL antigo, que não abre um
  jogo direto). O emulador entra como app comum se faltar.
- O aviso amarelo aparece quando o OPL do pendrive não é o que o PS2 Kit instala atualizado (`OplArgv`): sem OPL,
  ou OPL antigo/de outra origem. O programa não troca para o modo simples sozinho.
- **Jogos no pendrive:** os jogos que o PS2 Kit reconhece como seus, com **Capa…**, **Baixar capas que faltam**,
  **Pôr save de volta…**, **Tirar do pendrive**, **Copiar saves para o computador** e **Abrir pasta dos saves**.
- **Capa automática** (desde 18/12/2026, Etapa 17 parte 3): ver a seção "Capas da base libretro-thumbnails".
- **Ajustes do emulador** (recolhido): vídeo, imagem, pular quadros, som e desenho, gravados em `snes9x\ps2.cfg`.

Enquanto qualquer coisa grava, a seção usa o mesmo estado ocupado, barra e status da aba Apps, e as outras abas
ficam travadas como em qualquer gravação de app.

## O que vai no pendrive

Para cada jogo (exemplo com o título "Chrono Trigger"):

```
APPS\SNES - Chrono Trigger\title.cfg        title=Chrono Trigger / boot=SN_CHRONO_TRIGGER.ELF / argv1=mass:/SNES/Chrono_Trigger.sfc
APPS\SNES - Chrono Trigger\SN_CHRONO_TRIGGER.ELF   cópia do snes9x-ps2-r9.elf (conferida por SHA-256)
SNES\Chrono_Trigger.sfc                      a ROM (ou a cópia traduzida, Chrono_Trigger_traduzido.sfc)
ART\SN_CHRONO_TRIGGER.ELF_COV.png            a capa escolhida ou achada na base libretro-thumbnails (convertida para PNG)
```

- Cada jogo leva a sua cópia do emulador (cerca de 5 MB): é o que faz cada jogo ter nome e capa próprios no OPL.
- Ordem: ROM, depois ELF, depois `title.cfg` por último. Tudo vai como `.part` e é renomeado no fim; se algo falha,
  o que esta gravação criou é desfeito. Pendrive cheio: diz quanto liberar e não deixa nada pela metade.
- Nunca sobrescreve: nome já usado por outra coisa (arquivo, save, `.part`, ELF ou capa de outro app) faz o jogo pegar
  o próximo (`_2`, `_3`…). Regravar o **mesmo** jogo (mesmos bytes de ROM) reaproveita a pasta, o ELF e a ROM, e o save
  fica.
- `ArgvPrefix` (`mass:/SNES/`) fica num lugar só, `SnesNames.ArgvPrefix`, e os nomes de ROM são "seguros" por padrão
  (letras, números e `_`, `SnesNames.SafeRomNames`). **Nenhum dos dois foi conferido num PS2** (teste C1–C2 do roteiro).

## Capas da base libretro-thumbnails

Só no modo completo (o que cria item no OPL). A capa vem da base das capas do RetroArch
(`github.com/libretro-thumbnails/Nintendo_-_Super_Nintendo_Entertainment_System`, pasta `Named_Boxarts`), um arquivo por vez,
na hora, para o cache do programa (`<cache>/art/outros-consoles/`). Nada da base vem com o programa.

- **Ao gravar:** cada jogo **sem imagem escolhida** procura a capa. A imagem escolhida pela pessoa sempre ganha. Falha de capa
  nunca desfaz o jogo gravado.
- **Baixar capas que faltam:** o mesmo para os jogos do pendrive que estão sem capa (pelo nome do jogo e pela ROM do pendrive).
  Fica desligado quando todos já têm capa. Uma capa que já está no pendrive nunca é trocada por uma automática.
- O resultado diz quantas capas entraram, quantos jogos a base não tem e, se a internet falhou, que dá para tentar de novo
  pelo botão.

Como acha o nome do arquivo, parando no primeiro que der capa:

1. O nome do arquivo da ROM sem extensão (o de dentro do `.zip`), com `& * / : < > ? \ | "` e o acento grave trocados por `_`,
   pedido direto. No pendrive os nomes são "seguros" (`Super_Mario_World.sfc`), então quase sempre é o passo 2 que acha.
2. A lista de nomes do console (um pedido só por operação, guardada por 30 dias; sem conta o GitHub aceita 60 pedidos por
   hora), por **chave de título igual**, tentando o nome do arquivo da ROM, o nome que a pessoa deu ao jogo e o título de
   dentro da ROM. Chave: o texto antes do primeiro ` (` ou ` documento interno do projeto
(os desvios da construção estão no fim dele). Fica escondido com a seção: com `PendingFeatures.SuperNintendo` desligada,
nenhum pedido é feito.

**Quando o programa pergunta.** Só quando a seção tem ROMs na lista (pasta escolhida com pelo menos uma), nunca ao abrir o
programa. Uma vez por execução (`SnesBackend.TranslationsAsync` guarda a resposta, boa ou ruim); o arquivo fica em
`cache\traducoes\catalogo.json` por um dia. Sem internet, com resposta 404 (o repositório ainda é privado) ou com o
download indo parar fora dos hosts permitidos, a seção fica como na etapa 14, sem aviso nem erro; com uma lista velha
no cache, ela é usada. Só há aviso (texto cinza na seção) quando a pessoa pode fazer algo: catálogo de formato mais novo
("Atualize o PS2 Kit") ou catálogo com defeito. A busca roda à parte: a tela, as outras abas e a gravação não esperam por
ela.

**Endereço.** `ProductInfo.TranslationCatalogUrl` =
`https://raw.githubusercontent.com/SrCortez/traducoes-snes/main/catalogo.json`. Nunca leva chave de acesso.

**Leitura do catálogo** (`TranslationCatalog.Parse`, formato 1, até 2 MiB, até 5000 entradas). O arquivo é tratado como
não confiável: precisa ser UTF-8 válido (BOM aceito); tipo errado, texto vazio, longo demais (200 caracteres nos nomes,
2000 nos endereços), com caractere de controle ou de direção do texto derruba só aquela entrada; entradas repetidas
(mesmo CRC, grupo, versão e endereço) aparecem uma vez. Cada entrada precisa de `jogo`, `grupo`, `crcRom` (8 dígitos
hexadecimais, da ROM **sem** cabeçalho de copiadora) e `"semCabecalho": true` (falso ou ausente: entrada ignorada).
`progresso` fora de 0–100 não aparece. `pagina` só fica quando é `https` sem usuário no endereço.

**Quando uma entrada só avisa** ("Só no site do grupo", botão **Abrir site**): sem `download`; `autorizacao`
que não seja um sim claro (`própria`, ou começar com `autorizado`/`autorizada` e dizer onde está registrado, com data); endereço que não é `https` na porta normal, com usuário, ou com host fora de **qualquer** das duas
listas (a fixa do programa — `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`,
`raw.githubusercontent.com` — e a `hosts` do catálogo, que só pode estreitar); `bytes` fora de 1 B–16 MiB; `sha256` que
não tem 64 dígitos hexadecimais; `tipo` diferente de `bps`, `ips` ou `zip`.

**Ordem** (`TranslationCatalog.For`): as que baixam primeiro, depois as de 100%, depois a versão mais nova (números comparados
um a um: 1.10 depois de 1.9). A pessoa escolhe outra na caixa **Tradução do catálogo**.

**Download** (`Translations.DownloadAsync`): só para o cache do programa (`cache\traducoes\<sha256>.baixado` e
`<sha256>.ips`/`.bps`), nunca para o pendrive nem para a pasta de ROMs. Confere o host de novo, baixa com limite igual ao
tamanho do catálogo, confere o host **final** depois dos redirecionamentos (`HttpResult.FinalUri`, preenchido pelo
`HttpSource`), o tamanho e o SHA-256; o que falha não chega ao disco. Do cache, tamanho e SHA-256 são conferidos de novo
a cada uso; um arquivo mudado é apagado e baixado outra vez. Zip lido em memória: até 200 entradas; qualquer nome com
`..`, começando em `/` ou `\`, com `:` ou com caractere escondido recusa o zip inteiro; exatamente um `.ips` ou `.bps`
(lido até 16 MiB, contando os bytes); o primeiro `.txt` (de preferência "leia"/"readme") vira o leia-me: UTF-8 quando é
válido, senão Windows-1252, sem caracteres de controle, cortado em 20 000 caracteres. O começo do patch precisa ser
`PATCH` (IPS) ou `BPS1` (BPS), conforme o tipo.

**Na tela.** Coluna **Tradução** (só com catálogo: "Disponível (grupo, 100%)", "Só no site do grupo", "Em uso:
grupo" ou "—"), caixa **Tradução do catálogo** e botões **Traduzir**, **Abrir site** e **Créditos**. **Traduzir** baixa
(barra com porcentagem e **Cancelar**), confere o patch contra a ROM (`RomPatch.Check`) e o escolhe exatamente como o
arquivo de **Tradução…** da etapa 14: a linha é marcada, o título ganha " (traduzido)", e o patch só é aplicado ao gravar;
a ROM do computador nunca muda. Enquanto baixa, **Traduzir**, **Tradução…** e **Gravar no pendrive** ficam desligados com o
motivo; o resto da aba e as outras abas não travam. Se a pasta, o pendrive (outra unidade, não a mesma relida) ou a
escolha mudarem durante o download, ele não é aplicado e a tela diz para clicar de novo. **Créditos** mostra jogo, grupo,
versão, andamento, site, autorização registrada e, depois de baixar, o leia-me. **Tradução…** com arquivo continua igual.

## Ajustes do emulador

`snes9x\ps2.cfg`, chaves do port (`ps2/ps2_config.cpp`, lido em 16/12/2026): `video_mode` 0–5, `filter` 0–1,
`frameskip` -1–4, `sound` 0–2, `renderer` 0–1 (o 2 do port, diagnóstico, não é oferecido). Linhas desconhecidas ficam;
LF sem BOM; `.part` renomeado. Valem para todos os jogos do pendrive. **Caminho e chaves não conferidos num PS2** (C6).

## Entrada não confiável

ROM: tamanho entre 32 KiB e 16 MiB antes de ler; zip com no máximo 1000 entradas, só o nome final da entrada é usado
(sem caminho), e a entrada é lida só até o limite (zip-bomb). IPS/BPS: até 16 MiB, cada offset conferido, números
variáveis do BPS com limite. `title.cfg` e `ps2.cfg`: lidos só até 4 KiB e 64 KiB.

## Regras de gravação

Toda gravação passa pelo `SnesBackend`, que chama `WriteRules.WhyNot(root, TargetAction.SuperNintendo)` (fechado na
biblioteca de rede) e `Require(root)` antes de cada passo. A biblioteca de rede nunca chega à aba Apps como pendrive.
Fora do pendrive, o programa só grava na própria pasta (`dados\saves-snes` e o cache do emulador). Linha na tabela de
documento interno da biblioteca de rede.

## Licença

O Snes9x para PS2 (`github.com/MrSlopster/snes9x-ps2`, release `ps2-r9`, `snes9x-ps2-r9.elf`, 5.108.656 bytes,
SHA-256 `28E61974C87D99FDECFB55EAADFC787B9FFADB6A8C5490270AC987405ABD0EDE`) tem a licença do Snes9x, de **uso não
comercial**. O PS2 Kit não o embute: baixa da release do autor na hora e confere o SHA-256. Nenhuma ROM, patch ou capa
vem com o programa; ROM e patch também não são indicados por ele. As capas automáticas são baixadas na hora da base
libretro-thumbnails (licença não conferida), uma por vez, para o cache de quem usa. Ver [licencas-de-terceiros.md](licencas-de-terceiros.md).
