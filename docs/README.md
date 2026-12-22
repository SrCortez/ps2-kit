# Documentação do PS2 Kit

Para quem usa o programa, comece pelo [README](../README.md) da raiz. Aqui fica a documentação técnica, para quem quer
entender ou mexer no código.

## As telas

- [atualizar-pendrive.md](atualizar-pendrive.md): a aba Atualizar pendrive (backup, formatar, devolver, jogos novos, jogos de PS1 e o painel de jogos).
- [formatacao.md](formatacao.md): como o programa formata, o que prova que é o disco certo e o que nunca é formatado.
- [apps.md](apps.md): a aba Apps (OPL, wLaunchELF, Cheat Device, versões e Kit do OPL).
- [temas-do-opl.md](temas-do-opl.md): a aba Temas (lista do ThemeLab PS, zip ou pasta do computador, troca e remoção).
- [config-vmc-cheats.md](config-vmc-cheats.md): configuração por jogo, memory card virtual e cheats.
- [iso-zso.md](iso-zso.md): ISO, ZSO, leitura de disco e BIN/CUE no pendrive.
- [acervo-zso.md](acervo-zso.md): criar a ISO dos jogos que estão só em ZSO na pasta de jogos do computador.
- [nomes-dos-jogos.md](nomes-dos-jogos.md): os dois formatos de nome do OPL e a organização dos nomes do acervo.
- [artes-pelo-nome.md](artes-pelo-nome.md): artes de traduções que trocam o código do disco, achadas pelo nome do jogo ou pela lista de mods.
- [artes-no-padrao.md](artes-no-padrao.md): o que o OPL aceita nas artes, como o programa converte e o que espera a medição no console.
- [interface.md](interface.md): regras das telas e dos textos, para quem vai construir ou mudar uma tela.

## Formatos de arquivo

- [formato-fat32.md](formato-fat32.md): o FAT32 gravado pelo programa (tradução da FatFs).
- [formato-ul-cfg.md](formato-ul-cfg.md): o `ul.cfg` e os jogos partidos em pedaços para o OPL antigo.
- [formato-zso.md](formato-zso.md): o ZSO, conferido no código do OPL.
- [formato-cfg-vmc-cht.md](formato-cfg-vmc-cht.md): os arquivos de configuração, memory card virtual e cheats do OPL.
- [formato-cheats-popstarter.md](formato-cheats-popstarter.md): o `CHEATS.TXT` do POPStarter (modos dos jogos de PS1).

## Pacote, site e licenças

- [sobre-e-pacote.md](sobre-e-pacote.md): versão, tela Sobre e como gerar o pacote.
- [licencas-de-terceiros.md](licencas-de-terceiros.md): de onde vem cada aviso de licença.
- [portatil/LEIA-ME.txt](portatil/LEIA-ME.txt) e [portatil/LICENCAS.txt](portatil/LICENCAS.txt): os dois arquivos que acompanham o programa.
- [site/pagina-de-download.md](site/pagina-de-download.md) e [site/novidades.md](site/novidades.md): os textos do site.

## Marcas nos comentários do código

Comentários e testes citam marcas como `B-03` ou `E-07`. São os números dos achados de uma revisão interna do código
(A: formatação, B: Atualizar pendrive e cópia, C: downloads, D: acervo, ISO e ZSO, E: interface). O relatório dessa
revisão não faz parte deste repositório; o comentário ao lado de cada marca diz o que o teste ou o trecho garante.
