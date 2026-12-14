# Temas do OPL

A aba **Temas** põe no pendrive temas do OPL. Eles vêm de dois lugares: a lista do site
[ThemeLab PS](https://themelabps.pages.dev/) ou um zip ou pasta que a pessoa já tem no computador.

**Nada disto foi conferido num PS2 ainda.** O que está aqui foi lido no código do OPL e testado no computador.

## O que o OPL espera

- Uma pasta por tema, dentro de `THM`, com nome que começa com `thm_` (em minúsculas). O resto do nome é o que aparece
  na lista do OPL.
- Dentro dela, o arquivo `conf_theme.cfg` e as imagens, que no OPL atual precisam ser PNG.
- No máximo 64 temas na lista, somando todos os aparelhos.
- No console: **Configurações de Tela** (Display Settings) → **Temas** (Theme) → escolher → OK → **Salvar Mudanças**.

## A lista do site

O programa lê `https://themelabps.pages.dev/catalogo.json` quando a aba é aberta pela primeira vez, e de novo no botão
**Atualizar** (ou F5). Tema novo no site aparece sozinho, sem versão nova do programa.

**Só entram temas com versão para PS2:**

| Parte do catálogo | Quem entra | O que o cartão diz |
| --- | --- | --- |
| `temas` (do próprio site) | os que têm o bloco `ps2` | autor, licença e, se `conferido` for `false`, "Ainda não testado num PS2 de verdade." |
| `deFas` (feitos por fãs) | os de `console` igual a `ps2` | autor (ou "Autor não informado") e "licença não informada" |

Regras de leitura (`ThemeCatalog`):

- Item com campo faltando ou errado é pulado, e os outros continuam.
- O arquivo precisa ser `.zip`, ter até 64 MB e vir por https do mesmo site do catálogo. Endereço de outro site é recusado.
- `formato` maior que 1 pede uma versão mais nova do PS2 Kit, em vez de adivinhar.
- Sem internet, a parte do computador (zip e pasta) continua funcionando, e a lista que já estava na tela fica.

**Conferência do arquivo:** o zip baixado só é aberto se o tamanho e a soma SHA-256 forem os do catálogo. A soma vem do mesmo
site, então protege contra arquivo corrompido ou trocado no caminho, e não contra o próprio site ser invadido. Por isso o
zip passa também pelas proteções abaixo, iguais às de um zip da pessoa.

As prévias vêm uma de cada vez e ficam só na memória. Nenhum dado de quem usa vai nos pedidos. Nenhum tema vem dentro do
programa.

## Um zip ou uma pasta da pessoa

`ThemePackage` acha o tema onde ele estiver: solto no zip, dentro da pasta dele ou dentro de outra pasta. Vários temas no
mesmo zip: o programa pergunta se é para instalar todos. Um segundo `conf_theme.cfg` numa subpasta do tema (alguns trazem um
em `sound`) não vira outro tema.

Proteções, antes de escrever qualquer coisa no pendrive:

- nome que tenta sair da pasta (`..`, `/` no começo, `:`) recusa o zip inteiro;
- nome que o Windows não aceita (`CON`, ponto no fim…) também;
- só entram `.png .jpg .jpeg .bmp .cfg .ttf .otf .adp .ogg .wav .txt`; o resto fica de fora, e o programa diz quais;
- limites: 64 MB e 1.000 arquivos por tema, 16 MB por arquivo, 20.000 itens por zip. Conta o que sai de verdade, não o
  tamanho que o zip declara;
- numa pasta, procura até 4 níveis e não segue atalhos de pasta;
- JPG entra, com o aviso de que o OPL atual não abre.

## Gravar, trocar e remover

1. Copia tudo para `THM\ps2kit-tema-novo`. Sem o `thm_`, o OPL nunca lista um tema pela metade.
2. Se já havia um tema com o mesmo nome, e a pessoa disse sim, ele vai para `TEMAS-GUARDADOS\thm_<nome> AAAA-MM-DD`.
3. Troca o nome da pasta nova para `thm_<nome>`. Se isso falhar, o tema antigo volta para o lugar.

Dá para cancelar até o passo 2. **Remover** também só move para `TEMAS-GUARDADOS`: o programa não apaga tema de ninguém. O
exame do pendrive (Atualizar pendrive) conhece essa pasta e não a trata como sobra.

## No código

| Parte | Arquivo |
| --- | --- |
| Abrir e conferir zip ou pasta | `src/PS2Kit.Core/Themes/ThemePackage.cs` |
| Listar, instalar e remover no pendrive | `src/PS2Kit.Core/Themes/StickThemes.cs` |
| Catálogo, prévia e download do site | `src/PS2Kit.Core/Themes/ThemeLab.cs` |
| Tela | `ThemesViewModel`, `ThemeRows`, `ThemesView`, `ThemesBackend` (App) |

Os testes montam os próprios temas em pasta temporária e não usam a internet.

## Conferido no computador em 14/12/2026

- Com o catálogo de verdade: 22 temas do site e 19 de fãs. Os 41 baixaram, passaram na conferência e foram instalados numa
  pasta temporária; nenhum teve arquivo deixado de fora nem JPG.
- No programa aberto, com uma pasta no papel de pendrive: lista e prévias na tela, e dois temas instalados pelos botões.

Falta: ver os temas na lista do OPL e aplicar um deles num PS2.
