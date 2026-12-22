# Licenças de terceiros

Os avisos que acompanham o PS2 Kit estão em [portatil/LICENCAS.txt](portatil/LICENCAS.txt). O `scripts/publicar.ps1` copia
esse arquivo para a pasta do programa, ao lado do `LEIA-ME.txt`. O mesmo texto vai **embutido como recurso** no programa (é texto nosso de avisos, não programa de terceiro) e aparece em
Configurações → Sobre → Ver licenças; um teste confere que o recurso é igual a esse arquivo.

## O que é publicado e de onde veio cada texto

Copiado por comando em 02/12/2026, nunca escrito de memória. **Ao mudar a versão do .NET ou de um pacote, copie de novo.**

| O que | Versão | Arquivo de origem |
|---|---|---|
| FatFs (tradução para C#) | R0.16 patch 2 | `tools/fatfs-referencia/fonte/ff.c` (cabeçalho) e `LICENSE.txt` |
| CommunityToolkit.Mvvm | 8.4.2 | pacote NuGet: `License.md` e `ThirdPartyNotices.txt` |
| .NET (runtime) | 10.0.15 | pacote `microsoft.netcore.app.runtime.win-x64`: `LICENSE.TXT` e `THIRD-PARTY-NOTICES.TXT` |
| WPF / Windows Desktop | 10.0.15 | pacote `microsoft.windowsdesktop.app.runtime.win-x64`: `LICENSE`; avisos de terceiros do SDK 10.0.404 (`Microsoft.NET.Sdk.WindowsDesktop`) |
| System.Management e System.CodeDom | 10.0.15 | só a ficha do pacote (`.nuspec`): MIT, © Microsoft Corporation. Os avisos de terceiros deles são o mesmo arquivo do runtime |
| Termos da biblioteca .NET | - | `LICENSE.txt` da instalação do .NET |
| SharpCompress (abre os `.7z` dos apps e dos jogos) | 0.50.12 | `LICENSE` do repositório github.com/adamhathcock/sharpcompress (conferido em 05/12/2026): MIT, "Copyright (c) 2014  Adam Hathcock". O pacote NuGet não traz arquivo de licença (a ficha `.nuspec` diz MIT e 2025) |

**Não achado nesta máquina** (conferir antes de distribuir para outras pessoas):

- arquivo de licença dentro dos pacotes System.Management e System.CodeDom;
- arquivo de licença dentro do pacote SharpCompress 0.50.12 (usado o `LICENSE` do repositório);
- licença própria de `D3DCompiler_47_cor3.dll` e `vcruntime140_cor3.dll`, que vêm com o WPF;
- avisos de terceiros dentro do pacote do Windows Desktop (por isso foram usados os do SDK).

## Cheats de tela larga

Baixados na hora, um arquivo por clique, da coleção <https://github.com/PS2-Widescreen/OPL-Widescreen-Cheats> (endereço em
`src/PS2Kit.Core/GameConfig/cheat-sources.json`). A coleção **não tem licença declarada**; quem responde por ela autorizou o uso
em 14/12/2026, na issue #91. Condições que prometemos e que o código cumpre: um arquivo por vez, só a pedido; link para a
coleção; comentários dos autores mantidos no arquivo gravado; nada embutido nem republicado. `Enabled: false` desliga a função.

## Apps do PS2 (aba Apps)

Baixados na hora, da fonte de cada um, e conferidos por tamanho e SHA-256 antes de ir para o pendrive. **Nenhum vai
dentro do programa nem do repositório**: só endereço, nome, tamanho e soma, em `src/PS2Kit.Core/Apps/apps-sources.json`.
Detalhes em [apps.md](apps.md); cartões da Etapa 8 em [cartoes-etapa-08.md](cartoes-etapa-08.md).

| App | Projeto | Licença | De onde é baixado |
|---|---|---|---|
| Open PS2 Loader e idioma pt-BR | github.com/ps2homebrew/Open-PS2-Loader | AFL-3.0 | release `latest` do próprio projeto |
| wLaunchELF | github.com/ps2homebrew/wLaunchELF | sem licença declarada | release `latest` do próprio projeto |
| wLaunchELF ISR | github.com/israpps/wLaunchELF_ISR | sem licença declarada | release `latest` do próprio projeto (`BOOT-EXFAT.ELF`) |
| NHDDL | github.com/pcm720/nhddl | AFL-3.0 | release `v1.2.2` do próprio projeto |
| Neutrino | github.com/ps2max32/neutrino | AFL-3.0 | release `v1.2.2` **da NHDDL** (o par que o autor da NHDDL recomenda); o crédito vai ao projeto do Neutrino |
| Cheat Device | github.com/root670/CheatDevicePS2 | GPL-3.0 | release `v1.7.5` do próprio projeto |
| Snes9x (Super Nintendo), port para PS2 de MrSlopster | github.com/MrSlopster/snes9x-ps2 | licença própria do Snes9x, **uso não comercial** (não é GPL) | release `ps2-r9`, arquivo `snes9x-ps2-r9.elf` (5.108.656 bytes, SHA-256 fixo); **seção escondida até o teste no PS2** (Etapa 14) |

## Arquivos do POPStarter (jogos de PS1)

Quatro arquivos que o PS2 Kit **baixa na hora, guarda em `dados` e confere pela soma SHA-256**. **Nenhum vai dentro do
programa nem do repositório.** A lista (nome, endereço, soma e tamanho) está em `src/PS2Kit.Core/Ps1/ps1-sources.json`. Se a
soma não bate, o arquivo é jogado fora e nada é gravado no pendrive.

| Arquivo | De onde vem | Quem é o dono |
|---|---|---|
| `POPSTARTER.ELF` | <https://github.com/ConzZah/POPSicle> (`main`) | Fãs (POPStarter). Também é copiado como atalho de cada jogo |
| `POPS_IOX.PAK` | <https://github.com/AnimMouse/POPS-binaries> (`main`) | **Sony** (POPS, o emulador de PS1 do PS2), redistribuído por terceiro |
| `usbd.irx` | <https://github.com/IceWeedo/PS2BBL-OpenTuna-Update-Pack> (`MC/POPSTARTER`) | Projeto PS2SDK/ps2dev; espelho de terceiro |
| `usbhdfsd.irx` | mesmo repositório | Idem |

- `POPS_IOX.PAK` é arquivo da Sony: por isso o programa nunca o embute nem o inclui no repositório; só baixa da fonte
  registrada e grava no pendrive de quem usa o programa.
- Os dois `.irx` só vão para pendrive em exFAT. O oficial só existe em `.7z`; o espelho foi escolhido e a soma garante
  que são os mesmos arquivos.
- O memory card vazio (`SLOT0.VMC` e `SLOT1.VMC`) **não é copiado de ninguém**: é gerado por código nosso, pelo formato
  público do memory card de PS1.
- As artes de PS1 vêm da mesma base das artes de PS2 (`Luden02/psx-ps2-opl-art-database`), na pasta `PS1/` em vez de `PS2/`.
  Também são baixadas na hora e nunca embutidas. Não há capa de reserva de PS1 (a base `xlenore` é só de PS2).
- As capas de jogos de outros consoles (mod de PS2 que é jogo de outro console, apontado na nossa lista, e jogos da seção
  Super Nintendo) vêm da base `libretro-thumbnails` (<https://github.com/libretro-thumbnails>, um repositório por console;
  licença não conferida). Uma capa por vez, baixada na hora para o cache de quem usa; nenhuma entra no programa nem no
  repositório.

## FatFs (ChaN)

A formatação FAT32 acima de 32 GB (`Fat32Layout.cs` e `Fat32Writer.cs`) é uma tradução para C#, com mudanças, de
parte da FatFs. A fonte original, sem alteração, está em `tools/fatfs-referencia/fonte/`.

- Autor: ChaN. Cópia usada: espelho <https://github.com/abbrev/fatfs>, commit
  `ab992fcf2926b8a1ee3f0a8f9cefb6584174100d` (não é o site do autor).
- A única condição é manter o aviso abaixo em quem redistribui o código-fonte. O `LICENSE.txt` do projeto diz que a
  forma binária não precisa citar a FatFs; mostramos mesmo assim.

```text
/*----------------------------------------------------------------------------/
/  FatFs - Generic FAT Filesystem Module  R0.16 w/patch 2                     /
/-----------------------------------------------------------------------------/
/
/ Copyright (C) 2025, ChaN, all right reserved.
/
/ FatFs module is an open source software. Redistribution and use of FatFs in
/ source and binary forms, with or without modification, are permitted provided
/ that the following condition is met:
/
/ 1. Redistributions of source code must retain the above copyright notice,
/    this condition and the following disclaimer.
/
/ This software is provided by the copyright holder and contributors "AS IS"
/ and any warranties related to this software are DISCLAIMED.
/ The copyright owner or contributors be NOT LIABLE for any damages caused
/ by use of this software.
/
/----------------------------------------------------------------------------*/
```
