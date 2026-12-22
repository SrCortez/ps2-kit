# Artes feitas para mods

Esta pasta guarda capas e outras artes **feitas para** mods e traduções de fãs que a base de artes não tem e que não têm de
onde tirar as capas de um jogo original de PS2 (conversões de outros consoles, coleções), ou que ganharam capa própria.
Quando a base de artes não tem nada para o código do jogo, o PS2 Kit baixa daqui as artes que a lista
[`artes-de-mods.json`](../artes-de-mods.json) aponta. Ainda não há nenhuma: a primeira entra quando alguém fizer uma.

## O que entra

- Só arte **feita por quem envia**, ou com **permissão escrita do autor** (o link da permissão vai no pedido).
- **Não entram:** capa oficial copiada (da caixa, de loja ou de outro site de capas), logotipo de empresa e captura de tela do
  jogo original.
- Autor e licença são obrigatórios. A licença precisa deixar o projeto guardar e distribuir a imagem (por exemplo,
  CC BY 4.0 ou CC0).
- PNG colorido (não cinza), no tamanho padrão do tipo e com até 2 MB:

| Tipo | Para que serve | Tamanho (largura x altura) |
|------|----------------|----------------------------|
| `COV` | capa da frente | 140 x 200 |
| `COV2` | capa de trás | 242 x 344 |
| `LAB` | lombada | 18 x 240 |
| `ICO` | ícone | 128 x 128 |
| `LGO` | logotipo do mod | 300 x 125 |
| `SCR` e `SCR2` | telas do mod | 250 x 188 |
| `BG` | fundo | 640 x 480 |

## Como fica

Uma pasta por mod, com nome só de letras minúsculas sem acento, números e `-` (até 60 caracteres). Dentro dela, um arquivo
por tipo, com o nome do tipo: `COV.png`, `ICO.png` e assim por diante. Nada mais.

```text
artes-de-mods/
  mario-no-ps2/
    COV.png
    ICO.png
```

A linha do mod na lista diz a pasta, o autor, a licença e, de cada arquivo, o tipo, o SHA-256 e o tamanho em bytes:

```json
{
  "codigo": "SLUS_999.99",
  "nome": "Nome do mod",
  "artes": {
    "pasta": "mario-no-ps2",
    "autor": "Fulano",
    "licenca": "CC BY 4.0",
    "arquivos": [
      { "tipo": "COV", "sha256": "64 letras e números do SHA-256", "bytes": 23456 }
    ]
  }
}
```

No Windows, o SHA-256 sai com `Get-FileHash COV.png` no PowerShell (o programa aceita em maiúsculas ou minúsculas), e o
tamanho em bytes aparece em Propriedades do arquivo.

O programa só usa o arquivo se o tamanho e o SHA-256 baterem com a lista, e se for um PNG que o OPL mostra. Os testes do
projeto conferem cada pasta e cada arquivo daqui contra a lista: arquivo sem linha, linha sem arquivo ou imagem fora do padrão
não passam.

Como pedir: formulário **Artes de um mod ou tradução**, na página de avisos do projeto no GitHub (mais em
[`../LEIA-ME.md`](../LEIA-ME.md)).
