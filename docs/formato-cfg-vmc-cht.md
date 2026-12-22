# Formatos em disco do OPL (Open-PS2-Loader), verificados no codigo

Fonte: repo `ps2homebrew/Open-PS2-Loader`, branch master, commit `b3a21997` (2026-10-13). Numeros de linha = arquivos baixados nesse commit. Tags comparadas para o historico: 0.9, 0.9.3, v1.0.0, v1.1.0 (v1.1.0 e a ultima release; a master tem itens mais novos, marcados MASTER-ONLY).

Legenda: [V] = lido no codigo. [NV] = nao encontrado / nao verificado no codigo do OPL.

---------------------------------------------------------------------------
## 1. Arquivo de config por jogo

### Caminho e nome [V]
- `src/supportbase.c:777 sbPopulateConfig()`: `snprintf(path, ..., "%sCFG%s%s.cfg", prefix, sep, game->startup)`.
  - USB/BDM: prefix = `mass0:` (ou o prefixo do dispositivo BDM) e sep = `/` => `<raiz do pendrive>/CFG/<STARTUP>.cfg`.
  - `<STARTUP>` = `game->startup` = nome do executavel do BOOT2 do SYSTEM.CNF, sem `cdrom0:\` e sem `;1`, na grafia do SYSTEM.CNF, ex. `SLUS_123.45` (`GetStartupExecName`, supportbase.c ~line 75-115). Max 11 chars + NUL (`GAME_STARTUP_MAX 12`, include/supportbase.h:7).
  - Nome ISO "formato antigo" `SLUS_123.45.Nome.iso` (em CD/ ou DVD/): startup = os 11 primeiros chars do nome do arquivo (supportbase.c:320-327; `isValidIsoName` linha 62 exige `[4]=='_' [8]=='.' [11]=='.'`). ISO de nome livre: startup lido do SYSTEM.CNF montando a ISO.
  - Extensao fixa `.cfg` minuscula (FAT e case-insensitive).
- A pasta `CFG` e criada por `sbCreateFolders` (supportbase.c:842): `CFG THM LNG ART VMC CHT APPS` (+ `CD DVD`).
- Arquivos GLOBAIS (nao por jogo) ficam na raiz do mesmo dispositivo/particao onde esta `conf_opl.cfg`: `conf_opl.cfg conf_last.cfg conf_apps.cfg conf_network.cfg conf_game.cfg` (config.c:21-27; opl.c ~786-799 `bdmFindPartition(path,"conf_opl.cfg")` e `configInit(path)`; ou `mc?:OPL/` no memory card). `conf_game.cfg` = valores GLOBAIS de GSM/Cheat/PadEmu/PadMacro/OSD (ver item 2).

### CFG-DEV [V que NAO existe no OPL]
- Busca por `CFG-DEV` no repo (code search + grep nos arquivos baixados): zero ocorrencias. O OPL nunca escolhe entre `CFG` e `CFG-DEV`; a pasta e sempre `CFG`.
- `$ConfigSource` NAO escolhe pasta. E so a origem do conteudo (include/config.h:23-25): `0=DEFAULT`, `1=USER` (salvo pelo menu "Salvar" do jogo; menusys.c:1193), `2=DLOAD` (baixado da internet). Usado na UI: 1 mostra "Customized Settings", 2 mostra "Downloaded Defaults" (guigame.c:1451 `guiGameLoadConfig`).
- Importante para uma ferramenta: a "atualizacao de compatibilidade" do OPL (opl.c:1280 `compatUpdate`, host `sx.sytes.net`, URI `/oplcl/sync.ashx?code=%s&device=%d`, include/compatupd.h) baixa um cfg e faz `configMerge(itemConfig, downloaded)` (SOBRESCREVE chaves iguais) e grava `$ConfigSource=2`. So pula o jogo se `$ConfigSource==1` e a opcao "atualizar tudo" (`COMPAT_UPD_MODE_UPD_USR`) nao estiver ligada (opl.c:1338). => Se a ferramenta quer proteger os ajustes, deve gravar `$ConfigSource=1`.
- Origem real do nome "CFG-DEV": [NV] nao esta no OPL; provavelmente vem do banco de compatibilidade/OPL Manager (fora do codigo analisado).

### Codificacao / formato de linha [V]
- Texto, `chave=valor`, uma por linha. Leitura (`src/util.c:285 readFileBuffer`): separa por `\n` e remove 1 `\r` final => aceita LF e CRLF. Linha que COMECA com `#` e comentario (descartada, linha 353). Linha vazia ou sem `=` e descartada (log "Malformed").
- Parser (`src/config.c:72 splitAssignment`): pula espacos/tabs iniciais; separa no PRIMEIRO `=`; nao faz trim ao redor do `=` nem no fim do valor. Valor = resto da linha.
- Limites (include/config.h:135-136): chave `CONFIG_KEY_NAME_LEN 32` (31 uteis), valor `CONFIG_KEY_VALUE_LEN 256` (255 uteis); excedente e truncado (`allocConfigItem`, config.c ~122). Buffer de leitura 4096 (`openFileBuffer(...,4096)`).
- Sem tratamento de BOM nem de UTF-16: bytes crus. Um BOM UTF-8 grudaria na primeira chave. Escrever ASCII/UTF-8 SEM BOM. (Titulos com acento: OPL le bytes cru, so UTF-8 e razoavel; [NV] renderizacao.)
- Prefixos legados: linha `Nome:` (sem espaco inicial, sem `=`) define prefixo; linhas seguintes INDENTADAS com `=` viram `Nome_chave` (config.c:99 `parsePrefix`, :468 `configReadFileBuffer`). OPL nunca escreve nesse formato.

### Como o OPL le/escreve [V]
- Leitura: `sbPopulateConfig` faz `configAlloc` + `configRead` (carrega TODAS as chaves, inclusive desconhecidas) e depois acrescenta chaves so-de-memoria com `#` (`#Name #Size #Format #Media #Startup`, supportbase.c:813-826). Chaves `#...` NUNCA sao escritas.
- Escrita (`config.c:541 configWrite`): so se `modified`; abre com `O_WRONLY|O_CREAT|O_TRUNC` e REESCREVE O ARQUIVO INTEIRO, na ordem da lista em memoria (ordem do arquivo lido + chaves novas no fim), formato exato `"%s=%s\r\n"` (CRLF, linha 552), pulando chaves vazias e as que comecam com `#`.
- Chaves desconhecidas: PRESERVADAS (valor e ordem). PERDIDOS no regravar: linhas de comentario `#...`, linhas em branco, linhas malformadas, cabecalhos `Prefixo:`. Chaves duplicadas colapsam (`configSetStr` sobrescreve; vale a ultima ocorrencia). Chave > 31 chars e truncada.
- Inteiros gravados como `%d` decimal (`configSetInt`, config.c:330). Leitura: `atoi` (hex nao funciona).
- Cada chave removida pela UI usa `configRemoveKey` (some do arquivo).

---------------------------------------------------------------------------
## 2. Chaves lidas/gravadas (include/config.h:28-67; guigame.c `guiGameSaveConfig` 983, `guiGameLoadConfig` 1451)

### Regra GLOBAL x POR JOGO (GSM, Cheat, PadEmu, PadMacro, OSD)
`include/guigame.h`: `SETTINGS_GLOBAL 0`, `SETTINGS_PERGAME 1`.
- Em runtime (`supportbase.c sbPrepare` 573-680, `gsm.c:InitGSMConfig`, `cheatman.c:InitCheatsConfig`): se a chave `$XxxSource` EXISTE no cfg do jogo => usa os valores do jogo (`$EnableXxx` etc. do jogo); se NAO existe => usa os valores de `conf_game.cfg` (global). Observacao: o runtime testa so a EXISTENCIA da chave (`configGetInt` retorna 1), nao o valor. A UI so considera "por jogo" se valor==1. Sempre gravar `1`.
- UI salva: PERGAME => grava `$XxxSource=1` e so grava os valores que sao != 0 (zero => remove a chave). GLOBAL => remove `$XxxSource` do jogo e grava os valores em `conf_game.cfg`.
- "Remover ajustes" (`guiGameRemoveSettings`, guigame.c:1139) remove: `$ConfigSource $DMA $Compatibility $DNAS $AltStartup $ParentalLock`, todas GSM/Cheats/OSD/PadEmu/PadMacro (inclui os `*Source`), `$VMC_0/$VMC_1`. NAO remove `$CheatSelNNN`.

### Tabela
| Chave | Tipo | Significado | Fonte |
|---|---|---|---|
| `$Compatibility` | int bitmask | modos de compatibilidade (tabela abaixo). Ausente = 0. Gravado so se != 0 | guigame.c:1005; supportbase.c:579 |
| `$DMA` | int 0..7 | modo DMA do disco ATA (so dispositivo BDM tipo `ata`, flag `MODE_FLAG_COMPAT_DMA`, bdmsupport.c:833). 0=MDMA 0, 1=MDMA 1, 2=MDMA 2, 3=UDMA 0, 4=UDMA 1, 5=UDMA 2, 6=UDMA 3, 7=UDMA 4 (padrao 7; guigame.c:949 `dmaModes[]`). 7 NAO e gravado (remove a chave). Em pendrive USB e ignorado. bdmsupport.c:532-545: <3 => tipo 0x20 (MDMA), senao 0x40 (UDMA) e valor-3 | `guigame.c:996-1001, 1464` |
| `$AltStartup` | string (<=31) | nome do ELF/executavel alternativo a iniciar no lugar do startup (UI "Custom ELF"; GUI converte para MAIUSCULAS, guigame.c:83). Ausente => usa o startup | bdmsupport.c:521; guigame.c:1085 |
| `$DNAS` | string | "Game ID" (UI), 5 bytes em hex: `"%02X %02X %02X %02X %02X"` (system.c:369, ex. `1A 2B 3C 4D 5E`; o leitor ignora separadores e le 10 digitos hex => 5 bytes, config.c `configGetDiscIDBinary`). So e gravado se nao vazio (nunca removido pela UI ao esvaziar). Vai para `settings->DiscID` | guigame.c:1081; config.c ~443 |
| `$VMC_0`, `$VMC_1` | string (<=31) | nome (SEM extensao) do VMC do slot 1 e 2 (arquivo `VMC/<nome>.bin`). Vazio => chave removida | config.c:625-650 |
| `$ConfigSource` | int 0/1/2 | origem (ver item 1) | config.h:23 |
| `$ParentalLock` | int 1 | trava parental por jogo. MASTER-ONLY (commit 154fb8af, 2026-09-13). So existe valor 1; 0 => chave removida | guigame.c:1089-1098 |
| `$GSMSource` | int | 0/1 (ver regra acima) | |
| `$EnableGSM` | int 0/1 | liga GSM | |
| `$GSMVMode` | int 0..28 | indice na tabela `predef_vmode` (gsm.c:77-105; nomes em guigame.c `gsmvmodeNames`, 29 entradas) | |
| `$GSMXOffset`, `$GSMYOffset` | int -100..100 | deslocamento X/Y (dialogs.c:508,513) | |
| `$GSMFIELDFix` | int 0/1 | "FIELD fix" | |
| `$CheatsSource` | int | 0/1 | |
| `$EnableCheat` | int 0/1 | liga o PS2RD cheat engine | |
| `$CheatMode` | int 0/1 | 0 = "Auto Select Cheats" (TODAS as cheats do .cht ficam ligadas); 1 = "Select Game Cheats" (usuario escolhe na tela antes de iniciar; so mastercode ligada por padrao). Lido so se `$EnableCheat!=0` | cheatman.c:44-58, :272-290; supportbase.c:853 |
| `$CheatSel000`, `$CheatSel001`, ... | string (<=255) | MASTER-ONLY (commit 7cef2479, 2026-10-05): nomes das cheats opcionais marcadas, em modo 1. Comparacao do nome sem diferenciar maiusculas/espacos repetidos. Mastercode nunca e gravado (sempre ligado) | cheatconfig.c; config.h:61 |
| `$PADEMUSource` | int | 0/1 (so se compilado com PADEMU) | |
| `$EnablePadEmu` | int 0/1 | liga emulacao de pad (DS3/DS4) | |
| `$PadEmuSettings` | int bitmask | ver abaixo | |
| `$PadMacroSource` / `$PadMacroSettings` | int / int bitmask | ver abaixo | |
| `$CustomLanguageSource` | int | 0/1 | |
| `$OSDSettingsEnable` | int 0/1 | | |
| `$CustomLanguageValue` | int | id do idioma do OSD | |
| `$OSDAspectRatio` | int | aspecto OSD | |
| `$OSDVideoMode` | int | modo de video OSD | |

(Detalhe OSD: guigame.c:1380-1450; valores de enum nao detalhados aqui.)

### `$Compatibility` (bitmask; include/iosupport.h:63-72; UI dialogs.c:359-390; texto lng_tmpl/_base.yml)
A UI mostra rotulos "Mode 1".."Mode 6" (labels `MODE1`..`MODE6`) e, ao selecionar, a dica (`HINT_MODEn`):
| Bit | Valor | Rotulo na UI | Dica (nome real) | O que faz no codigo |
|---|---|---|---|---|
| 0 | 0x01 | Mode 1 | Accurate Reads | `IOPCORE_COMPAT_ACCU_READS` (supportbase.c:~595) |
| 1 | 0x02 | Mode 2 | Synchronous Mode | `IOPCORE_COMPAT_ALT_READ` |
| 2 | 0x04 | Mode 3 | Unhook Syscalls | flag `_CompatMask` repassada ao ee_core (system.c:963) |
| 3 | 0x08 | Mode 4 | Skip Videos | `IOPCORE_COMPAT_0_SKIP_VIDEOS` (PSS tamanho 0 e pula .BIK) |
| 4 | 0x10 | Mode 5 | Emulate DVD-DL | `IOPCORE_COMPAT_EMU_DVDDL` |
| 5 | 0x20 | Mode 6 | Disable IGR | `IOPCORE_ENABLE_POFF` |
| 6,7 | 0x40,0x80 | (sem UI) | "Unused" em 1.0+/master | ignorados no codigo atual |
`COMPAT_MODE_COUNT 6` (iosupport.h:72): a UI so le/escreve os bits 0-5; ao salvar pela UI os bits 6-7 somem. O valor e a soma dos bits, ex. Mode 1+4 = `5`.

### `$PadEmuSettings` (guigame.c:651-652 grava; modules/pademu/pademu.c:101-123 + src/system.c:940 `gPadEmuSettings >> 8` leem)
- bits 0-7: modo (0 = DS3/DS4 USB, 1 = Bluetooth; `gPadEmuSettings & 0xFF` escolhe o modulo `bt_pademu` vs `usb_pademu`, system.c:547).
- bits 8-11: pad habilitado por porta (bit 8 = porta 1, bit 9 = porta 2; bits 10-11 = portas 3-4 do multitap; 0xE00 ligados quando multitap).
- bits 16-19: vibracao por porta (16+porta).
- bit 24: multitap ligado. bit 25: porta do multitap (valor-1, 0/1). bit 26: "workaround" (pad_options, fake DS3).
- Observacao: o bit 24 pos-deslocamento e sobrescrito pelo ee_core (iopmgr.c:192, flag "mcemu carregado").
`$PadMacroSettings` (struct em guigame.c:46-63; `.raw`): bits 0-3 left_stick_slowdown, 4-7 right_stick_slowdown, 8 l_slowdown_enable, 9 l_slowdown_toggle, 10 r_slowdown_enable, 11 r_slowdown_toggle, 12 lx_invert, 13 ly_invert, 14 rx_invert, 15 ry_invert, 16-17 turbo_speed (gravado como 4 - valor da UI). [ordem de bits de bitfield em GCC/MIPS little-endian, de baixo para cima; nao testado em hardware]

### Lista de modos GSM (indice -> nome; guigame.c:`gsmvmodeNames`, gsm.c `predef_vmode[29]`)
0 NTSC; 1 NTSC Non Interlaced; 2 PAL; 3 PAL Non Interlaced; 4 PAL @60Hz; 5 PAL @60Hz Non Interlaced; 6 PS1 NTSC (HDTV 480p @60Hz); 7 PS1 PAL (HDTV 576p @50Hz); 8 HDTV 480p @60Hz; 9 HDTV 576p @50Hz; 10 HDTV 720p @60Hz; 11 HDTV 1080i @60Hz; 12 HDTV 1080i @60Hz Non Interlaced; 13 VGA 640x480p @60Hz; 14 @72Hz; 15 @75Hz; 16 @85Hz; 17 VGA 640x960i @60Hz; 18-22 VGA 800x600p @56/60/72/75/85Hz; 23-26 VGA 1024x768p @60/70/75/85Hz; 27 VGA 1280x1024p @60Hz; 28 VGA 1280x1024p @75Hz.

### Chaves informativas (Title, Genre, ...) [V]
- NAO sao tratadas pelo codigo de jogo do OPL. Quem as le e o TEMA: elemento `AttributeText attribute=<chave>` faz `configGetStr(configDoJogo, <chave>)` (src/themes.c:239-278). Qualquer chave `AttributeText/AttributeImage` que o tema nomeie e lida do mesmo `CFG/<ID>.cfg`.
- Tema padrao embutido (misc/conf_theme_OPL.cfg:88-174), pagina "info": texto: `Title`, `Genre`, `Release`, `Developer`, `Description` (so este quebra linha, 574x80), mais `#Size` e imagens `#Media`, `#Format` (internas, nao gravadas) e imagens por atributo: `Vmode`, `Aspect`, `Scan`, `Rating`, `Device`.
- Rotulos traduzidos so para Title/Genre/Release/Developer/Size/Description (themes.c:~148-160); outras chaves usam o proprio nome.
- Valores dos atributos-IMAGEM (themes.c:599-640, textures.c:181-215): valor com `/` => textura `<chave>_<depois da barra>`; sem barra => nome de textura direto. Texturas internas existentes: `Aspect_s|w|w1|w2`, `Device_1..6|all`, `Rating_0..5`, `Scan_240p|240p1|480i|480p|480p1..5|576i|576p|720p|1080i|1080i2|1080p`, `Vmode_multi|ntsc|pal`. Ex.: `Rating=Rating/4` ou `Rating=Rating_4`; `Vmode=Vmode/ntsc`; `Aspect=Aspect/w`.
- `Players`, `Notes`, `Parental` (como texto), `Rating` como numero etc.: NAO ha uso no OPL/tema padrao. Se existem em arquivos do OPL Manager, o OPL apenas os preserva (e eventual tema customizado pode exibi-los). Nada no codigo as le.

---------------------------------------------------------------------------
## 3. Formatos antigos / conversao

- O OPL NAO tem rotina de conversao de cfg de jogo. [V] (grep de legacy/old/convert em config.c, opl.c, supportbase.c, guigame.c: so existe `configReadLegacyIP` para IPCONFIG.DAT de rede e `GAME_FORMAT_OLD_ISO` para nome de ISO.) "Atualizar CFGs antigos" e funcao do OPL Manager, nao do OPL.
- Nao ha chave `Compatibility` sem `$` em nenhuma versao analisada (0.9, 0.9.3, 1.0.0, 1.1.0, master): sempre `$Compatibility` (config.h historico, tag 0.9 ja tinha `$AltStartup $VMC $Compatibility $DMA $DNAS`). `$VMC_0/_1` identicos em 0.9 e hoje (config.c tag 0.9 `configGetVMC`).
- Mudancas reais de significado/nomes (para converter arquivos velhos):
  1. `$CallbackTimer` (existia em 0.9/0.9.2, `CONFIG_ITEM_CDVDMAN_TIMER`) foi removida antes de 0.9.3. Pode ser apagada.
  2. `$GSMSkipVideos` (0.9.x) foi removida no commit 674d6b6d (2016-10-19, "Skip Videos: Three methods ... on a single place"); passou a ser o bit do `$Compatibility`: `COMPAT_MODE_4 (0x08)`, antes "0 PSS mode", agora "Skip Videos". Converter: `$GSMSkipVideos=1` => `$Compatibility |= 8`; remover a chave.
  3. Bits 6 e 7: em 0.9.3 `0x40 = High Module Storage` e `0x80 = Hide DEV9 module` (COMPAT_MODE_COUNT 8). Em 1.0.0+ ficam "Unused" (COMPAT_MODE_COUNT 6; verificado em iosupport.h de 0.9.3 e v1.0.0). Converter: mascarar `& 0x3F`.
  4. Apareceram depois (chaves novas, nao conversao): `$ConfigSource` (0.9.3), `$GSMSource $EnableGSM...$GSMFIELDFix` (GSM por jogo; FIELD fix 2018), `$CheatsSource $EnableCheat $CheatMode` (2016, commit c982b410), `$PADEMUSource $EnablePadEmu $PadEmuSettings` (2017), `$PadMacro*` (2021), `$CustomLanguage*`/`$OSD*` (2022-2023), `$ParentalLock` por jogo e `$CheatSelNNN` (master 2026).
  5. Nomes de rotulo: UI sempre mostrou "Mode 1..6" (lang_English.lng em 0.9.3 tinha "Mode 1..8", em v1.1.0 "Mode 1..6"). O nome real vem da dica.
  6. Nome de ISO: `GAME_FORMAT_OLD_ISO` (`SLUS_123.45.Nome.iso`, ainda suportado) x `GAME_FORMAT_ISO` (nome livre). Nao afeta o cfg: o cfg sempre e `CFG/<startup>.cfg`.

---------------------------------------------------------------------------
## 4. VMC (memory card virtual) para jogos de PS2

> O formato **de dentro** do cartão (superbloco, FAT, entradas, ECC, `.psu`, arquivo do PCSX2) e o que o programa faz
> com ele estão em documento interno do projeto e
> `docs/memory-card-por-dentro.md` (Etapa 7).

### Pasta, nome, extensao [V]
- Arquivo: `<prefixo BDM>VMC/<nome>.bin` (`sysCheckVMC`, system.c:1044-1048: `"%sVMC%s%s.bin"`; bdmsupport.c:358 `"%sVMC/%s.bin"`). `$VMC_n` guarda so `<nome>`, sem `.bin`, ate 31 chars (buffers de 32).
- Nome padrao sugerido pela UI: `<grupo>_<slot>` (slot 0/1), ex. `SLUS_123.45_0`; ou o ID de GRUPO se o jogo estiver em `src/vmc_groups.c` (291 grupos, ex. `XEBP_100.01`, funcao `getGroupIdForTitleId`, guigame.c:217). Botao "Use Generic" grava `generic_0` / `generic_1` (guigame.c ~ 296-327). Ou seja, o compartilhamento e o fluxo previsto.
- Tamanhos oferecidos na UI: 8, 16, 32, 64 MB (`VMCSizes`, guigame.c ~195). Criacao aceita qualquer `createSize` inteiro; no lancamento qualquer tamanho inteiro em MB com superbloco valido e aceito (system.c:1076-1079 `size % 1048576`). A UI mostra "Invalid VMC file, size is incorrect" para tamanhos fora de 8/16/32/64 (guigame.c:~ 148-166). O gerador de PC (`pc/genvmc`) aceita 1..1024 MB.

### Validacao no lancamento [V] (`sysCheckVMC` com `createSize=0` + superbloco, system.c:1070)
Aceita se: `strncmp(magic,"Sony PS2 Memory Card Format",27)==0` E `mc_type==2` E `tamanho_do_arquivo == pages_per_cluster * clusters_per_card * page_size` E tamanho multiplo de 1 MiB. Senao tamanho=0 (invalido).
Alem disso (bdmsupport.c:345-395): o arquivo precisa ser CONTIGUO no FAT (`USBMASS_IOCTL_GET_LBA`, `USBMASS_IOCTL_CHECK_CHAIN`); LBA inicial + tamanho tem de caber em 32 bits. Fragmentado => erro "VMC %s file is fragmented. Continue with Memory Card in slot %d?". [NV] se exFAT e suportado pelo driver BDM (nao verificado; a regra pratica e FAT32 e arquivo criado de uma vez, sequencial).

### O que acontece se `$VMC_0` aponta para arquivo inexistente [V] (bdmsupport.c:345-399)
- `have_error=1` ao ver o nome; `sysCheckVMC` devolve -1 => nao ativa o emulador. Pergunta na tela: "Error accessing VMC %s. Continue with the Memory Card in slot %d?" (`ERR_VMC_CONTINUE`). Se o usuario recusar, o jogo NAO inicia; se aceitar, inicia SEM VMC (usa o memory card fisico daquele slot). Em auto-launch so loga "VMC error" e segue sem VMC.
- O OPL NAO cria VMC no lancamento. A criacao acontece na tela "Configure VMC" (guigame.c:`guiGameShowVMCConfig`): ao fechar o menu de VMC com um nome definido (parametro `validate=1`) e arquivo inexistente, ele cria com o tamanho escolhido (padrao 8 MB). Esse ramo chama `itemCheckVMC(name, size)` => `sysCheckVMC(createSize>0)` => `fileXioDevctl("genvmc:", 0xC0DE0001, ...)` com `VMC_size_mb=createSize`, `VMC_blocksize=16`, `VMC_card_slot=-1` (system.c:1088-1096).
- Mudar o tamanho de um VMC existente = apaga e recria (formata de novo) (system.c:1083-1085; dica "Changing the size will reformat the VMC").
- Um mesmo VMC pode ser compartilhado por varios jogos (so nomes iguais em `$VMC_n`; ex. grupos de vmc_groups.c; "generic_0"). Dois jogos ao mesmo tempo nao ocorrem. Slot 1 e slot 2 devem ser arquivos diferentes ([NV] se o mesmo arquivo nos 2 slots e bloqueado; nao ha checagem no codigo lido).
- Os VMC por HDD/SMB usam outro caminho (device-hdd.c/device-smb.c do mcemu); aqui so BDM/USB foi detalhado.

### O gerador: sim, escreve uma imagem totalmente formatada [V]
`modules/vmc/genvmc/genvmc.c: vmc_mcformat()` (linha 289) e a copia de PC `pc/genvmc/src/genvmc.c` (mesmo algoritmo; uso `genvmc <MB> <arquivo>`, blocksize 16, tamanho 1..1024 MB). Nao ha pagina "virgem": o arquivo e escrito por inteiro, sequencialmente (`open(O_RDWR|O_CREAT|O_TRUNC)` e escreve todos os clusters; bom para ser contiguo).

Layout (N = tamanho em MB; todos os numeros abaixo vem das constantes do codigo):
- Unidade de arquivo: CLUSTER de 1024 bytes = 2 paginas de 512 bytes. `pagesize=512`, `pages_per_cluster=2`, `cluster_size=1024`, `blocksize=16` paginas (=8 KB; `clusters_per_block=8`). **SEM ECC no arquivo**: o arquivo guarda so os 512 bytes de dados de cada pagina; o ECC e calculado em tempo real pelo mcemu (`mcemu.c do_read -> CalculateECC`, linhas ~700-710). Tamanho do arquivo = N*1048576 bytes; `clusters_per_card = N*1024`.
- Apagado inicial: todo o arquivo preenchido com `0xFF` (blocos de 16 KB; flag 0x10 de erase-zeros NAO setada, entao 0xFF = apagado).
- Superbloco = cluster 0 (1024 bytes): primeiro `memset 0xFF` do cluster, depois copia os 384 bytes de `MCDevInfo` (struct identica a `vmc_superblock_t` de include/mcemu.h). Campos:
  - `magic[28]` = `"Sony PS2 Memory Card Format "` (28 chars, com espaco final) + `version[12]` = `"1.2.0.0"` (resto zero) => texto total `"Sony PS2 Memory Card Format 1.2.0.0"`.
  - `pagesize`=512, `pages_per_cluster`=2, `blocksize`=16, `unused`=0 (o mcemu.h diz 0xFF00 para este campo, mas o genvmc grava 0; [V] genvmc nao seta -> 0 dado o `devinfo` estatico zerado).
  - `clusters_per_card`=N*1024; `alloc_offset` e `alloc_end` calculados (abaixo); `rootdir_cluster`=0; `backup_block1`= clusters_per_card/8 - 1; `backup_block2`= clusters_per_card/8 - 2; `unused2[8]`=0.
  - `ifc_list[32]`: 0xFFFFFFFF exceto as entradas usadas; `bad_block_list[32]` = -1 (0xFFFFFFFF) todas.
  - `cardtype`=2, `cardflags`=0x2B, `unused3`=0, `cluster_size`=1024, `FATentries_per_cluster`=256, `clusters_per_block`=8, `cardform`=1 (gravado como -1 durante a criacao e 1 so no fim = "formatado completo"), `rootdir_cluster2`=0, `unknown1`=0, `unknown2`=0, `max_allocatable_clusters` = (clusters_per_card/1000)*1000+1 (derivado de genvmc.c:415; ex. 8 MB => 8001), `unknown3/4`=0 (nao setados), `unknown5`=-1.
- Area de FAT:
  - `fat_length = ((clusters_per_card*4 - 1)/1024) + 1` clusters (8 MB => 32); `ifc_length = ((fat_length*4 - 1)/1024) + 1` (8 MB => 1; maximo 32).
  - `ifc_list[j] = blocksize/2 + j = 8 + j` (cluster 8 em diante; clusters 1-7 ficam 0xFF).
  - Cada cluster de indirect-FAT (IFC) contem u32 little-endian com o numero (absoluto) de cada cluster de FAT; a FAT comeca em `8 + ifc_length` (8 MB: clusters 9..40). Cluster nao usado dentro do IFC = 0.
  - `alloc_offset` = cluster logo depois da FAT (8 MB: 41). `alloc_end` = `(clusters_per_card/8 - 2)*8 - alloc_offset` (8 MB: 8176-41 = 8135). Os 2 ultimos blocos (16 clusters) sao os blocos de backup e ficam fora da area alocavel.
  - Entradas da FAT (u32 LE, relativas a `alloc_offset`): `0x7FFFFFFF` = livre; a entrada 0 = `0xFFFFFFFF` (fim da cadeia do diretorio raiz); posicoes alem do fim da area alocavel no ultimo cluster de FAT = `0`.
- Diretorio raiz = cluster `alloc_offset + 0` (cluster relativo 0): 2 entradas `McFsEntry` de 512 bytes cada (=1024 = 1 cluster): `.` (mode `0x8427` = exists|0x0400|subdir|R|W|X, length=2, cluster=0, dir_entry=0) e `..` (mode `0xA426` = exists|hidden|0x0400|subdir|W|X, length=2, cluster=0, dir_entry=0); datas created/modified = hora atual (campos Resv2,Sec,Min,Hour,Day,Month em decimal, Year u16; no IOP via `btoi` do RTC; a copia de PC converte de forma estranha, [NV] se importa). Estrutura `McFsEntry` (genvmc.c PC linhas 82-94): mode u16 @0, unused u16 @2, length u32 @4, created 8B @8, cluster u32 @16, dir_entry u32 @20, modified 8B @24, attr u32 @32, unused2[7] @36, name[32] @64, unused3[416] @96 = 512 bytes.
- Resumo para uma ferramenta propria: gerar os mesmos bytes; copiar o algoritmo de `vmc_mcformat` (e simples: ~100 linhas). Alternativa: um arquivo gerado por `pc/genvmc` e identico ao do console.
- O arquivo e usado em modo raw por setor (LBA do arquivo vai direto para o `mcemu`), por isso tem de estar contiguo e sem compressao.

---------------------------------------------------------------------------
## 5. Cheats

### Caminho [V]
`src/supportbase.c:853 sbLoadCheats()`: `"%sCHT/%s.cht"` => `<raiz do pendrive>/CHT/<STARTUP>.cht` (startup igual ao cfg, ex. `CHT/SLUS_123.45.cht`). Lido so se `$EnableCheat` valido (global ou por jogo). Se faltar: aviso "No cheats found" (`bdmsupport.c:~500`); falha de leitura = erro ao carregar.

### Formato aceito (`src/cheatman.c`, `include/cheatman.h`) [V]
- Arquivo texto lido inteiro (sem limite de tamanho; `read_text_file(...,0)`), bytes cru (sem decodificacao UTF-8/BOM; BOM viraria lixo na 1a linha). Linhas separadas por LF; CR e espacos sao removidos (trim). Linha maxima 255 chars (`CHEAT_LINE_MAX`); acima disso e cortada.
- Comentarios: o texto a partir de QUALQUER `#` ou `//` na linha e descartado (`term_str(line, is_cmt_str)`, em qualquer posicao, nao so no inicio). => nomes de cheat NAO podem conter `#` nem `//`.
- Linha de CODIGO: contem EXATAMENTE 16 digitos hexadecimais e nenhum outro caractere alem de espacos (`is_cheat_code`), p.ex. `10B8DAFA 00003F00` (endereco 8 hex + valor 8 hex; espacos opcionais/em qualquer lugar). Qualquer outra linha nao vazia = NOME de cheat.
- Nome: sem aspas especiais (aspas ficam no nome, como texto). Limite 128 chars (`CHEAT_NAME_MAX`). So o ULTIMO nome antes de um codigo vale (linha de titulo do jogo no topo e sobrescrita pelo primeiro nome de cheat, inofensivo).
- Estrutura: nome, depois 1+ linhas de codigo => uma cheat. Codigos seguintes sem novo nome continuam na mesma cheat. Cheat sem codigo e ignorada. Codigo `00000000 00000000` e ignorado e `addr==0` encerra a lista no motor (`set_cheats_list`).
- Mastercode: nao e sintaxe especial; e uma cheat cujo NOME normalizado (minusculas, espacos colapsados) e `mastercode`, `master code` ou `enable code (must be on)` (`cheatConfigIsMasterCode`, cheatconfig.c; MASTER-ONLY; na 1.1.0 a identificacao pode ser diferente [NV]). Ela fica sempre ligada. Para o motor, um codigo cujo endereco satisfaz `(addr & 0xFE000000)==0x90000000` e tratado como HOOK (ee_core/src/cheat_api.c:53), max `MAX_HOOKS 5`.
- Limites: `MAX_CODES 250` cheats por arquivo; `MAX_CHEATLIST = 5*2 + 250*2 = 510` u32 (255 pares endereco/valor no total ativado, incluindo hooks) para o motor.
- Apenas codigos CRUS (decifrados). Nao ha decifragem (CodeBreaker/ARMAX) no OPL; o motor (ee_core/src/cheat_engine.S, tipos 0-7, 9=hook, C, D, E) executa endereco/valor como estao. Codigos cifrados virariam 16 hex validos e seriam gravados na memoria como lixo.
- Exemplo aceito:
```
Mastercode
901F0A18 0C0516F9
Infinite Health
201F9A54 000003E7
Infinite Ammo // comentario
2012AB10 00000063
2012AB14 00000063
```

### `$EnableCheat` / `$CheatMode`: ver tabela do item 2. Selecao por jogo (`$CheatSelNNN`) e MASTER-ONLY.

---------------------------------------------------------------------------
## 6. Jogos de PS1 (POPStarter)
[V] O codigo do OPL (src, include, ee_core, modules) nao contem referencia a POPS, VCD nem CHEATS.TXT (grep `POPS|popstarter|VCD|CHEATS.TXT` em src/include: vazio). O OPL so lista/lanca apps ELF (pasta `APPS`) e jogos PS2. Cheats/ajustes de PS1 ficam no POPStarter (`CHEATS.TXT` na pasta do jogo/POPS) ou no OPL Manager; NAO estao no OPL. [NV] formato de CHEATS.TXT (fora do codigo do OPL).

---------------------------------------------------------------------------
## Resumo de risco para a ferramenta
1. Ao editar um `CFG/<ID>.cfg`: ler tudo, mudar so as chaves necessarias, preservar o resto; regravar sem BOM, de preferencia CRLF (`\r\n`) como o OPL. Comentarios `#` e linhas em branco serao perdidos quando o OPL regravar o arquivo (a ferramenta pode mantê-los, mas o OPL nao).
2. Gravar `$ConfigSource=1` ao personalizar (senao a "Atualizar compatibilidade" sobrescreve).
3. `$Compatibility` e a soma de bits 0x01..0x20; nao usar bits 0x40/0x80.
4. VMC: arquivo `VMC/<nome>.bin`, tamanho N MB, superbloco acima, contiguo; `$VMC_0=<nome>` sem extensao.
5. CHT: nomes sem `#` e sem `//`; so codigos crus.
