# Artes no padrão do OPL

Como o PS2 Kit grava as artes (capa, verso, lombada, ícone, logo, telas e fundo) para o OPL mostrar. Etapa 4 do
plano de melhorias; desenho em
documento interno do projeto.

**Nada daqui foi conferido num PS2.** As regras vêm da leitura do código do OPL; a medição no console (tarefa 10 do
plano) ainda não foi feita.

## O que o OPL aceita (lido na fonte)

| Regra | Valor | Onde |
| --- | --- | --- |
| Formato | só PNG, desde 22/10/2024 | [commit `c5a12a0a`](https://github.com/ps2homebrew/Open-PS2-Loader/commit/c5a12a0a5b6810c574cc8988b24523dd2bceabc5), `src/textures.c` |
| Nome | `ART/<código>_<TIPO>.png` | `bdmGetImage` em `src/bdmsupport.c` |
| Lado máximo | 1024 de largura e de altura | `src/textures.c` |
| Memória de vídeo por imagem | até 720 × 512 × 4 = 1.474.560 bytes | `src/textures.c` (`maxSize`) |
| Cores | 24 e 32 bits, paleta de 8 e de 4 bits; tons de cinza são recusados | `src/textures.c` |
| PNG entrelaçado | não conferido | sem tratamento próprio na fonte |

Endereço da versão lida: [Open-PS2-Loader em `b3a2199`](https://github.com/ps2homebrew/Open-PS2-Loader/tree/b3a2199795fe89ba7e2dd7b843354472dff2c3eb).
A conta da memória segue `gsKit_texture_size` ([gsKit](https://github.com/ps2dev/gsKit/blob/master/ee/gs/src/gsTexture.c)):
blocos de 256 bytes, 8×8 pontos em cores cheias e 16×16 em paleta. Fora de qualquer limite, o OPL mostra a capa padrão,
como se a arte não existisse. Pela conta, a maior capa 7:10 em cores cheias que cabe é 490×700.

No código: `ArtStandard.OplShows` (`src/PS2Kit.Core/Art/ArtStandard.cs`). O tipo da imagem vem do conteúdo, nunca da
extensão: `ImageHeader.TryRead` lê só o começo do arquivo (33 bytes no PNG; no JPG, bloco a bloco até o tamanho, no
máximo 1 MB).

## Tamanho de cada tipo

| Tipo | Na tela | Tamanho |
| --- | --- | --- |
| COV | Frente | 140×200 |
| COV2 | Verso | 242×344 |
| LAB | Lombada | 18×240 |
| ICO | Ícone | 128×128 |
| LGO | Logo | 300×125 |
| SCR, SCR2 | Tela 1, Tela 2 | 250×188 |
| BG | Fundo | 640×480 |

São os tamanhos da base de artes e do OPL Manager (`ArtStandard.SizeOf`). O OPL não exige esses tamanhos: o tema padrão
estica a arte até a área dela.

## O que o programa faz hoje

- **Toda arte vai em PNG** (0.12.2): a baixada, a do computador e a de uma pasta de artes importada.
- **Arte que o OPL já mostra vai byte a byte**, sem ser refeita, só com o nome `.png` (`ArtInstaller.GoesAsIs`).
- **Arte que o OPL não mostra** (JPG, tons de cinza, lado acima de 1024 ou memória acima do limite) é convertida por
  `WpfArtConverter`, com as classes de imagem do Windows, sem biblioteca nova. A imagem original nunca é alterada.
- **Escolher artes, "do arquivo…"** (17/12/2026, ainda sem versão): a prévia mostra exatamente o que vai para o pendrive.
  A legenda diz o que houve:
  - `do computador`: a imagem vai como está;
  - `do computador, ajustada para 140 × 200`: mudou de tamanho ou de formato;
  - `… (cortei as beiradas)` ou `… (com faixas nas bordas)`: veja "Encaixe" abaixo.

  A prévia convertida fica em `previa-artes` dentro da pasta de cache do programa, com um nome por imagem, tipo e versão
  do arquivo. Imagem que não serve mostra o motivo no lugar da prévia e não é escolhida: Salvar deixa aquele tipo como
  estava no pendrive. O que vai para o pendrive continua sendo feito da imagem original, na hora de salvar.
- **Verificar pendrive** junta as artes que o OPL não mostra num Aviso só, com **Corrigir**, e as que não dá para ler em
  outro, sem Corrigir. Detalhes em [verificar-pendrive.md](verificar-pendrive.md).

### Encaixe

Nunca distorce. Até 12% de diferença de proporção, corta o excesso dos dois lados, ao centro (é o caso da foto
3000×4000 do celular como capa). Acima disso, a imagem entra inteira, com faixas: pretas em COV, COV2, LAB, SCR, SCR2 e
BG; transparentes em ICO e LGO. A redução usa cores pré-multiplicadas, para a borda transparente não ganhar contorno
escuro, e a foto do celular é girada pela orientação gravada pela câmera (EXIF 274).

### Cores

A conversão grava em cores cheias: 24 bits quando a imagem é toda opaca, 32 bits quando tem transparência. Uma capa
140×200 em cores cheias cabe com folga na memória que o OPL reserva.

## Guardar as originais

Corrigir, no Verificar pendrive, converte cada arte para `<nome>.png.part`, copia a original para
`ARTES-ORIGINAIS\AAAA-MM-DD\` na raiz do pendrive, confere a cópia pelo tamanho e só então põe a nova no lugar. Nome
repetido ganha ` (2)`. O programa nunca apaga essa pasta.

## À espera da medição no console

O desenho deixa três desfechos (obrigatória, sugerida, dispensável) para a pergunta "vale gravar em 8 bits, no tamanho
do tipo?". Enquanto a medição não sai, **o programa não muda o que grava**: só converte o que o OPL não mostra, em cores
cheias, e o Verificar não aponta arte "fora do padrão" que o OPL mostra.

O que já está pronto para quando a medição sair:

- **`PaletteReducer`** (`src/PS2Kit.Core/Art/PaletteReducer.cs`, 17/12/2026): reduz para até 256 cores por corte pela
  mediana, guardando a transparência suave (vários níveis de alfa), coisa que a conversão do WPF não faz (ela troca a
  transparência por sim ou não). Só contas sobre bytes, no Core, testado em `PaletteReducerTests`. **Ainda sem uso.**
  Falta conferir se o `PngBitmapEncoder` grava a transparência da paleta; o teste está no plano (tarefa 5,
  `Palette_transparency_survives_the_encoder`) e só faz sentido quando a gravação em 8 bits entrar.
- **`scripts/criar-artes-de-medicao.ps1`** (17/12/2026): desenha as capas dos grupos A a F (número grande sobre degradê,
  nenhuma arte de terceiro) numa pasta nova do computador. Recusa pasta que já existe e unidade que não seja disco fixo;
  não grava em pendrive. A pessoa copia a pasta `ART` de cada grupo à mão.

  ```powershell
  powershell -File scripts\criar-artes-de-medicao.ps1 -Saida C:\medicao-artes -Codigos SLUS_203.12,SLUS_209.46
  ```

  | Grupo | Capa |
  | --- | --- |
  | A | PNG 24 bits, 490×700 |
  | B | PNG 8 bits (paleta), 140×200 |
  | C | PNG 24 bits, 140×200 |
  | D | JPG, 140×200 |
  | E | PNG 24 bits, 1000×1400 |
  | F | PNG 8 bits entrelaçado, 140×200 |

- **`docs/medicoes/modelo-artes-no-ps2.md`**: o modelo do resultado, com o critério do desenho já copiado. A medição
  vira `docs/medicoes/AAAA-MM-DD-artes-no-ps2.md`.

Quando o resultado sair: se for "obrigatória" ou "sugerida", a conversão passa a gravar em 8 bits (com o `PaletteReducer`
nas imagens com transparência) e o Verificar passa a apontar arte fora do padrão; se D aparecer, E aparecer ou F não
aparecer, `ArtStandard.OplShows` e esta página mudam.

## O que falta conferir

- No PS2: as artes convertidas aparecem; grupo D confirma (ou desmente) que a 1.2.0 Beta 2271 não mostra JPG; grupo E
  confirma o limite de memória; grupo F responde o PNG entrelaçado.
- Logo e ícone com transparência convertidos, num tema que os usa.
- Fora do escopo, anotado: artes devolvidas de um backup voltam como estavam (podem ser `.jpg`; o Verificar as aponta).

## Diferenças entre o plano de 13/12 e o que foi construído

- O plano previa `ArtStandard.Policy` (o desfecho num valor só) e `ArtStandard.Judge`; o que foi construído na 0.12.2 só
  separa "o OPL mostra" de "não mostra" (`OplShows`). O desfecho entra junto com o resultado da medição.
- A conversão grava em cores cheias, não em 8 bits.
- O conversor não decide se a imagem vai como está: quem decide é `ArtInstaller.GoesAsIs`, e a prévia usa a mesma regra.
- Os textos de erro da imagem do computador são os de `Strings.resx` (`Art_Local…`), mais curtos que os do desenho.
- O script da medição é só ASCII, como os outros de `scripts/` (o PowerShell 5.1 lê arquivo sem BOM como ANSI), e não
  UTF-8 com BOM como dizia o plano.
