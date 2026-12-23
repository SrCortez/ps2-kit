# PS2 Kit

> **Versão de testes.** Use com um pendrive que você possa apagar.

Programa grátis para Windows que prepara o pendrive ou o HD externo do PS2 (e o pendrive do PS3): formata para o que
você vai usar, põe os jogos com o nome certo para o Open PS2 Loader (OPL), baixa as capas e as artes, parte a ISO para o
OPL antigo e instala ou atualiza os aplicativos do PS2.

![A aba Jogos do PS2 Kit, com cinco jogos no pendrive](docs/imagens/tela-jogos.png)

*A aba Jogos. A captura foi feita com uma pasta de teste e jogos de nomes inventados.*

## In English

PS2 Kit is a free Windows program that prepares the USB drive or external hard drive of a PS2 (and the USB drive of a PS3)
for Open PS2 Loader (OPL): it formats the drive, gives the games the right names, downloads covers and installs PS2 apps.
The program is in Portuguese and English: on a Windows that is not in Portuguese it opens in English, and the choice
**Idioma / Language** is in Settings > About. The English texts were translated from the Portuguese and are still being
reviewed; if something reads wrong, please open an issue.

## En español

PS2 Kit es un programa gratis para Windows que prepara la memoria USB o el disco duro externo de una PS2 (y la memoria USB
de una PS3) para Open PS2 Loader (OPL): formatea, pone los nombres correctos a los juegos, descarga las carátulas e instala
las apps de la PS2. El programa está en portugués, inglés y español: en un Windows en español se abre en español, y la opción
**Idioma / Language** está en Configuración > Acerca de. Los textos en español se tradujeron del portugués y todavía se
están revisando; si algo se lee mal, por favor abre un issue.

## Baixar

Página de versões: <https://github.com/SrCortez/ps2-kit/releases>.

- Windows 10 ou 11, de 64 bits.
- Nada a instalar: o programa vem numa pasta (`PS2 Kit`) e já leva tudo o que precisa. Extraia o zip, abra a pasta e dê
  dois cliques em **PS2 Kit.exe**.
- Na primeira vez o Windows pode mostrar "O Windows protegeu o computador" ou "Editor desconhecido", porque o programa
  não é assinado. Como abrir e como conferir se o download está inteiro: [docs/site/pagina-de-download.md](docs/site/pagina-de-download.md).
- O que mudou em cada versão: [docs/site/novidades.md](docs/site/novidades.md).

## O que ele faz

O pendrive, cartão ou HD externo USB é escolhido numa caixa no topo da janela. As abas:

- **Atualizar pendrive**: para um pendrive que já tem jogos. Lê o que está nele, corrige os nomes, deixa você tirar,
  manter e pôr jogos (de PS2 e de PS1) a partir da pasta de jogos do computador e confere tudo antes de fazer. Quando
  precisa formatar no meio do caminho, faz um backup antes e devolve os jogos depois.
- **Jogos**: arraste ISOs (ou uma pasta) para a janela. O programa dá o nome certo para o OPL, diz se é CD ou DVD, avisa
  o que está errado e como resolver, e copia mostrando a velocidade e o tempo que falta. Também:
  - parte o jogo em pedaços de 1 GB para o OPL antigo (`ul.cfg`);
  - baixa as artes (capa, verso, lombada, ícone, logo, telas e fundo) e deixa trocar por outra ou por uma imagem sua;
  - grava como ZSO (ISO comprimida) e converte entre ISO e ZSO no pendrive;
  - cria ISO ou ZSO a partir do disco de um jogo de PS2, pelo leitor de CD/DVD do computador;
  - configura cada jogo para o OPL, cria cartões de memória virtuais (VMC), edita os cheats e procura o de tela larga (16:9);
  - põe jogos de PS1 para abrir pelo POPStarter (`.cue` com `.bin`, `.zip` ou `.vcd`).
- **Apps**: instala e atualiza no pendrive o OPL, o wLaunchELF e o Cheat Device, baixados da fonte de cada um, e mostra
  a versão que está no pendrive e a que está disponível.
- **Temas**: muda a aparência do OPL. Mostra os temas de PS2 do site [ThemeLab PS](https://themelabps.pages.dev/), com
  imagem e autor, e põe no pendrive o que você escolher. Também instala um zip ou uma pasta que você já tem.
- **Formatar** (**apaga tudo** o que está no disco escolhido): PS2 com exFAT, PS2 com FAT32 ou PS3 com FAT32. Mostra o
  que será apagado e só segue depois que você digita a letra do disco. Depois dá para testar se o pendrive é
  falsificado (que diz ter mais espaço do que tem).
- **Configurações**: a pasta de jogos do computador (o "acervo"), organizar os nomes dela (com desfazer), criar a ISO
  dos jogos que estão só em ZSO, e a seção **Sobre**, com a versão, os créditos e as licenças.

## O que ele nunca faz

- Não traz jogo, BIOS, artes, temas nem programa de PS2 de terceiro (OPL, wLaunchELF, Cheat Device) dentro dele. O que precisa
  é baixado da fonte registrada, na hora em que você pede.
- Nunca formata disco interno nem o disco do Windows: só pendrive, cartão e HD externo USB, e sempre depois de você
  confirmar.
- Não é atualizado sozinho.
- É grátis e não tem anúncio dentro do programa.

## Aviso legal

O PS2 Kit não fornece jogos nem BIOS, e não diz onde consegui-los. Use o programa só com cópias dos jogos que você tem.
O autor não apoia a pirataria e não responde pelo uso que cada pessoa faz do programa. O programa é oferecido como
está, sem garantia de nenhum tipo: formatar apaga tudo o que está no disco escolhido, e conferir o disco antes de
confirmar é com você.

PlayStation, PS2 e PS3 são marcas da Sony Interactive Entertainment. O PS2 Kit é um projeto independente, sem ligação
com a Sony nem com os autores do OPL, do wLaunchELF, do Cheat Device ou do POPStarter.

## Achou um erro?

Avise em <https://github.com/SrCortez/ps2-kit/issues> (o botão **Avisar de um erro**, em Configurações → Sobre, abre
essa página). Falha de segurança não vai ali: veja o [SECURITY.md](SECURITY.md).

Quando algo dá errado, a janela de erro tem o botão **Copiar detalhes**: mande esse texto junto com o que você estava
fazendo. O registro dos erros e das formatações fica em `dados\log`, ao lado do programa (botão **Abrir a pasta dos
registros**, em Configurações → Sobre).

## Apoie o projeto

O programa é grátis e continua grátis. Se ele ajudou você, um Pix a partir de R$ 2 ajuda a manter o desenvolvimento: [apoiar com Pix](https://livepix.gg/srcortez). Doar não libera nada a mais.

## Para quem programa

Requer o .NET 10 SDK (`winget install --id Microsoft.DotNet.SDK.10 -e`).

```
dotnet build
dotnet test
dotnet run --project src/PS2Kit.App
```

- Os testes não tocam disco removível nem rede. Os que formatam VHD de verdade ficam ignorados e só rodam por
  `scripts/testar-formatacao-vhd.ps1`, como administrador. **Nenhum teste pode tocar em disco físico.**
- Para testar sem pendrive, use "Usar pasta (teste)…" na caixa do topo e escolha uma pasta qualquer. O botão só aparece
  na compilação de desenvolvimento, ou abrindo o programa com `--pasta-teste`: o programa distribuído não mostra. Por `dotnet run` o
  programa pode recusar formatar: use a pasta solta (abaixo).
- `scripts/publicar.ps1` monta a pasta solta em `publish/PS2 Kit` (com `-Destino "<pasta>"`, cria ou atualiza a pasta
  escolhida). `LEIA-ME.txt` e `LICENCAS.txt` vão junto; os dados baixados ficam em `dados`, ao lado do programa.
- `scripts/empacotar.ps1` monta o zip e a soma SHA-256 em `publish/site`. A versão fica num lugar só, o
  `Directory.Build.props`. Passo a passo: `docs/sobre-e-pacote.md`.
- O repositório público é uma cópia limpa do repositório de trabalho, montada por `scripts/exportar-publico.ps1` (o
  script fica só lá): ele deixa de fora os documentos internos e recusa a cópia se sobrar nome, caminho de máquina ou
  link quebrado. Por isso o histórico público começa num commit único.

Estrutura:

- `src/PS2Kit.Core`: regras (ISO, `SYSTEM.CNF`, `ul.cfg`, nomes, formatação, ZSO, apps, PS1), sem interface.
- `src/PS2Kit.App`: interface WPF (usa `CommunityToolkit.Mvvm`). Os textos das telas ficam em
  `src/PS2Kit.App/Strings.resx` e são usados pelos ViewModels e pelos `.xaml`.
- `tests/PS2Kit.Core.Tests` e `tests/PS2Kit.App.Tests`: testes (xunit); os das telas rodam sem abrir janela.
- `tools/IconMaker`: refaz o ícone do programa (`ps2kit.ico`) a partir do desenho; como usar em
  `docs/atualizar-pendrive.md`.
- `tools/fatfs-referencia`: a FatFs original, usada só para gerar dados de teste da formatação FAT32.

Documentação técnica em `docs/` (índice em [docs/README.md](docs/README.md)): `formatacao.md` e `formato-fat32.md` (como o programa formata), `nomes-dos-jogos.md` e
`formato-ul-cfg.md` (nomes e `ul.cfg`), `iso-zso.md` e `formato-zso.md`, `apps.md`, `config-vmc-cheats.md`,
`atualizar-pendrive.md` (aba Atualizar pendrive), `acervo-zso.md`, `interface.md` (regras das telas e dos textos) e
`licencas-de-terceiros.md`.

Regras do projeto para quem mexe no código: textos ao usuário em português do Brasil, sem jargão, e todo erro diz o que
fazer; nada de terceiro embutido (só baixado na hora, da fonte registrada); nenhum caminho fixo de máquina no código;
`dotnet build` sem avisos.

## Créditos e licenças

- **Licença do PS2 Kit:** [GPL versão 3](LICENSE). É software livre: você pode usar, estudar, modificar e redistribuir;
  quem redistribuir uma versão modificada tem de manter a mesma licença e oferecer o código-fonte. O programa é
  oferecido sem garantia. Copyright (C) 2026 SrCortez.
- **Baixados na hora, nunca embutidos:** os cheats de tela larga da comunidade
  ([OPL-Widescreen-Cheats](https://github.com/PS2-Widescreen/OPL-Widescreen-Cheats)), Open PS2 Loader, wLaunchELF, Cheat Device, POPStarter e os arquivos de que ele
  precisa, as bases de artes e a lista de nomes dos jogos. Cada um é do seu autor; a seção **Sobre** do programa mostra
  o dono e a licença de cada fonte.
- **Dentro do programa:** .NET e WPF (Microsoft), CommunityToolkit.Mvvm, SharpCompress, System.Management e a
  formatação FAT32, que é uma tradução para C# da FatFs (ChaN). Os avisos de licença estão em
  [docs/portatil/LICENCAS.txt](docs/portatil/LICENCAS.txt), que acompanha o programa.
- **Como é feito:** o PS2 Kit é um projeto do SrCortez, que usa IA para criar ferramentas que facilitam a vida de quem
  joga. As ideias, as decisões e os testes de uso são do autor; a maior parte do código e da documentação foi escrita
  com o Claude Code. O código é aberto para quem quiser conferir.
