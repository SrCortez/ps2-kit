# Lista de artes para mods

`artes-de-mods.json` diz ao PS2 Kit de qual jogo original saiu cada mod ou tradução de fã que trocou o código do disco. Com
isso o programa usa no mod as capas do jogo original. A lista só tem códigos, nomes e, para as artes feitas para um mod, os
dados de cada arquivo: **nenhum jogo, patch ou link**. As únicas imagens ficam na pasta [`artes-de-mods/`](artes-de-mods/LEIA-ME.md).

## Como sugerir um mod

O jeito mais fácil é o formulário **Artes de um mod ou tradução**, na página de avisos do projeto no GitHub. Quem usa o
GitHub pode mandar a linha pronta:

```json
{
  "codigo": "MALL_026.04",
  "nome": "Battle Stadium D.O.N (BR)",
  "original": "SLPS_256.75",
  "nomeOriginal": "Battle Stadium D.O.N."
}
```

- `codigo`: o código do mod, como aparece na coluna **Código** da tela Jogos.
- `nome`: como o mod se chama.
- `original` e `nomeOriginal`: o código e o nome do jogo de PS2 que foi modificado.

## O que entra

- Só mod ou tradução cujo código a base de artes não conhece. Se as capas já aparecem, não precisa de linha.
- Só quando dá para confirmar qual é o jogo original. Capa errada é pior do que nenhuma.
- Para usar as capas de um jogo original, ele precisa ser **de PS2**. Um mod que é jogo de outro console pode apontar a capa
  desse jogo (veja "Capa do jogo de outro console", abaixo); coleções de emulador ficam com as artes feitas para elas.
- Dois mods podem usar o mesmo código: ponha uma linha para cada um, e o programa decide pelo nome.

## Artes feitas para um mod

Para um mod que **não tem** jogo original de PS2 (conversão de outro console, coleção), ou que ganhou capa própria, a linha
pode apontar artes feitas para ele, guardadas em `artes-de-mods/`. Nesse caso `original` e `nomeOriginal` são opcionais:

```json
{
  "codigo": "SLUS_999.99",
  "nome": "Nome do mod",
  "artes": {
    "pasta": "nome-do-mod",
    "autor": "Fulano",
    "licenca": "CC BY 4.0",
    "arquivos": [
      { "tipo": "COV", "sha256": "64 letras e números", "bytes": 23456 }
    ]
  }
}
```

- `pasta`: só letras minúsculas sem acento, números e `-`, até 60 caracteres. O programa monta o endereço sozinho; a lista
  nunca traz link.
- `autor` e `licenca`: obrigatórios, até 200 caracteres.
- `arquivos`: de 1 a 8, um por tipo (`COV`, `COV2`, `ICO`, `LAB`, `LGO`, `SCR`, `SCR2`, `BG`), cada um com o SHA-256 e o tamanho
  em bytes (até 2 MB).
- Com `original` também, os tipos que as artes próprias não trazem vêm do jogo original.

**Só entra arte feita por quem envia ou com permissão escrita do autor.** Capa oficial copiada, logotipo de empresa e captura
de tela do jogo original não entram. Tamanhos e formato: [`artes-de-mods/LEIA-ME.md`](artes-de-mods/LEIA-ME.md).

## Capa do jogo de outro console

Para um mod de PS2 que é um jogo de outro console (um Super Mario 64 rodando no PS2), a linha pode apontar a capa desse jogo na
base [libretro-thumbnails](https://github.com/libretro-thumbnails) (as capas do RetroArch). O programa baixa só essa capa, na
hora, para o computador de quem usa; nada da base entra aqui.

```json
{
  "codigo": "SLUS_999.98",
  "nome": "Mario 64 no PS2",
  "capaDeOutroConsole": { "console": "Nintendo - Nintendo 64", "arquivo": "Super Mario 64 (USA)" }
}
```

- `console`: o nome do sistema como a base escreve, igual ao nome do repositório com espaços no lugar de `_`
  (`Nintendo_-_Nintendo_64` vira `Nintendo - Nintendo 64`). Só letras sem acento, números, espaço, `-` e `.`, até 80.
- `arquivo`: o nome do arquivo na pasta `Named_Boxarts` desse repositório, **sem** `.png`, escrito exatamente como lá
  (`Super Mario 64 (USA)`). Até 200 caracteres, sem `/ \ : * ? " < > |` e sem começar com ponto. Para achar: abra
  `https://github.com/libretro-thumbnails/<repositório>/tree/master/Named_Boxarts` e procure o jogo.
- Pode vir junto com `artes` (a arte feita para o mod ganha) e com `original` (completa os outros tipos).
- Coleção (três jogos num disco) não tem capa única na base: aponte a capa de um dos jogos, ou não ponha o campo.

O programa não adivinha o console pelo nome do mod: vale o que está escrito aqui. A capa é redesenhada em pé para o OPL.

Uma linha com `artes` (ou `capaDeOutroConsole`) que quebra alguma regra perde esse campo (e, sem nenhum dos outros, sai
inteira). Os testes do programa recusam
essa linha, e conferem que cada pasta e cada arquivo de `artes-de-mods/` tem a sua linha e bate com ela.

Quem cuida do projeto confere cada linha e cada arte antes de aceitar. Os testes do programa recusam linha repetida ou com
código inválido.
