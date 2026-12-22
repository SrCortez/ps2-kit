# Memory card virtual por dentro (Etapa 7)

Desenho: documento interno do projeto
(é a autoridade sobre o formato) · plano: documento interno do projeto
· roteiro de prova: documento interno do projeto.

**Estado (17/12/2026): construída, não provada.** Nada desta etapa foi conferido num PS2, no PCSX2 nem com um cartão que
um console já usou. Tudo o que grava num cartão do pendrive fica **escondido na versão Release** até passar no PS2.

## O que a pessoa vê

Aba **Jogos**, botão **Memory cards…** na linha do título da lista do pendrive (ao lado de **Verificar pendrive…**).
Desligado sem pendrive ou com o pendrive em uso, com os motivos de sempre. Abre a janela **Memory cards do pendrive**:

- caixa **Cartão** com os `VMC\*.bin` do pendrive (o que não abre aparece "(não abre)"), e o espaço livre do cartão;
- a lista de saves: **Jogo** (nome da base de títulos; senão o do `icon.sys`; senão a pasta), **Nome no cartão**,
  **Tamanho**, **Data**, **Pasta**. Save com defeito aparece "(com defeito)" e não exporta;
- em pendrive exFAT, o aviso que já existe na janela Configurar (`VmcStore.ExFatText`).

| Botão | O que faz | Release |
|---|---|---|
| **Exportar save…** | Grava o save escolhido num `.psu` no computador. O cartão só é lido. | à mostra |
| **Levar para o PCSX2…** | Grava uma cópia do cartão, no formato do PCSX2 (`.ps2`, com ECC), no computador. | à mostra |
| **Importar save…** | Põe um `.psu` no cartão; o cartão de antes fica guardado como `<nome>.bin.anterior`. | **escondido** |
| **Voltar ao cartão anterior** | Troca o cartão pelo guardado (e de novo, destroca). | **escondido** |
| **Trazer do PCSX2…** | Grava um cartão do PCSX2 como cartão **novo** no pendrive, com o nome que a pessoa escrever. | **escondido** |

Nada é o botão padrão: Enter nunca grava. A janela não fecha enquanto grava.

### Onde fica o "escondido"

`src/PS2Kit.App/PendingFeatures.cs`: `PendingFeatures(bool MemoryCardWrites)`, com `Current` **ligado na compilação
Debug e desligado na Release**. A janela recebe uma instância (os testes passam ligada ou desligada). Desligado: a
fileira `WriteActions` some, `ImportCommand`, `RestorePreviousCommand`, `BringCommand` e `ConfirmBringCommand` respondem
"não" em `CanExecute`, e mesmo chamados à força voltam antes de abrir janela ou perguntar; o aviso de cartão a recuperar
também não aparece. Não há atalho nem arrastar que chegue a eles. As etapas 11 e 12 acrescentam a sua chave no mesmo
registro. Testes: `MemoryCardsImportTests.In_the_release_build_nothing_reaches_the_writes`,
`MemoryCardsConvertTests.Bring_is_hidden_in_the_release_build`, `MemoryCardsViewTests.Write_buttons_exist_only_where_the_switch_is_on`.

## Gravar no computador (regra do projeto, aprovada em 14/12/2026)

Só **Exportar save…** e **Levar para o PCSX2…**: o arquivo escolhido na janela Salvar como. Grava num `.part` novo ao
lado (nunca num que já exista: tenta `<arquivo>.1.part` e seguintes), relê, compara byte a byte e confere o conteúdo
(o `.psu` lido de volta dá o mesmo save; o `.ps2` volta ao mesmo cartão), e só então troca pelo nome escolhido. Só apaga
o `.part` que ele mesmo criou.

## O código

Tudo em `src/PS2Kit.Core/MemoryCards/`, código próprio a partir da descrição do formato (nenhuma biblioteca nova).

| Arquivo | Papel |
|---|---|
| `McLayout.cs` | Lê o superbloco e recusa o que não conhece (versão, tamanhos, blocos de reserva, FAT indireta). |
| `McEntry.cs`, `McDate.cs` | Entrada de diretório de 512 bytes; datas no fuso do Japão. |
| `McCard.cs` | Abre o cartão: confere a FAT inteira, monta o **mapa de dono** de cada cluster (raiz, cada save), marca o save com defeito em vez de travar. Ciclo, cadeia cruzada, cluster fora da faixa, campo absurdo: defeito, sem laço infinito e sem reservar memória pelo que o arquivo diz. |
| `IconSys.cs` | O nome do jogo no `icon.sys` (Shift-JIS). |
| `PsuFile.cs` | Lê e grava `.psu`; recusa antes de reservar memória se o arquivo diz ter mais do que tem. |
| `McCardEditor.cs` | Importa **na memória**: devolve uma imagem nova, o cartão aberto não muda. Confere o resultado reabrindo do zero: nenhum defeito, todo outro save igual (dados, modo, datas, e os bytes de cada cluster que já tinha dono), o novo igual ao importado. |
| `MemoryCardStore*.cs` | Ler, exportar, importar, voltar ao anterior, trazer e levar. |
| `McEcc.cs`, `Pcsx2Card.cs` | O código de correção de cada página e o arquivo do PCSX2 (páginas de 528 bytes). |

### Importar, passo a passo

1. Ler o `.psu` (até 64 MB; nome de pasta e de arquivo: 1 a 31 caracteres ASCII visíveis, sem `/ \ ? * :`).
2. Ler o cartão **de novo** do pendrive e conferir que é o mesmo que a janela abriu (SHA-256). Cartão com save com
   defeito ou gravação do PS2 interrompida: recusa (o botão já vem desligado com o motivo).
3. Save com a mesma pasta: só depois da pergunta de troca. Apaga na memória só o que o mapa diz ser dele; nunca segue o
   cluster de arquivo vazio (há ferramenta que grava 0, que é a raiz).
4. Montar a imagem nova (`McCardEditor`) e conferir.
5. Gravar no pendrive: espaço livre ≥ cartão + 16 MB; `VMC\<nome>.bin.part` de uma vez (`SetLength`, `Flush(true)`);
   reler **direto do pendrive** (`UncachedReadStream`) e comparar; um pedaço só (`countExtents`); o `.bin` atual ainda
   igual ao lido; nenhum `.bin.troca` (troca parada) presente; `.bin.anterior` velho → `.bin.troca`; `.bin` →
   `.bin.anterior`; `.part` → `.bin`; reler o `.bin` novo no lugar; **só então** apagar o `.bin.troca`.
   Falha em qualquer passo: cada arquivo volta ao nome que tinha (o `.anterior` velho inclusive). Falta de energia no
   meio: nenhum cartão some; a janela mostra o aviso e **Voltar ao cartão anterior** termina.
6. Reabrir a lista.

### Voltar ao cartão anterior

Troca por um terceiro nome: `.bin` → `.bin.troca`, `.bin.anterior` → `.bin`, `.bin.troca` → `.bin.anterior`. Se parou
no meio, a próxima vez termina a troca; nada é apagado, nunca (o `.part` não conta: é gravação não conferida).

Toda combinação de `.bin` (B), `.anterior` (A), `.troca` (T) e `.part` tem saída pela janela
(`MemoryCardStoreWriteTests.Every_state_has_a_way_out_that_deletes_no_card`, as 16):

| Arquivos | Aviso (`CardsToRecover`) | O que **Voltar ao cartão anterior** faz |
|---|---|---|
| B, ou B + A | nenhum | troca normal (só com A) |
| só A, ou só T | `Mc_Recover` ("sumiu", porque o cartão não está na lista) | o guardado volta a ser o `.bin` |
| A + T | `Mc_Recover` | A → B, T → A |
| B + T | `Mc_RecoverSwap` (cartão na lista; importar desligado) | T → A |
| B + A + T | `Mc_RecoverExtra` | T vira um cartão novo `<nome>_salvo` (`_salvo2`…, até 31 letras, nome sem nenhum arquivo) |

Enquanto houver `.troca`, importar é recusado (`SwapPending`, também no Core). **Trazer do PCSX2** e a criação de cartão
em **Configurar…** recusam um nome que tenha `.bin.anterior` ou `.bin.troca` (`VmcStore.KeptCopyText`). `.anterior` e
`.troca` não terminam em `.bin`: nem o OPL, nem a lista de cartões, nem **Apagar sobras** os enxergam.

### PCSX2

O arquivo do PCSX2 é o mesmo sistema de arquivos com 16 bytes depois de cada página de 512 (12 de ECC, 4 sem uso). Qual
dos dois é decide-se **pelo superbloco**: arquivo = clusters × 1024 é sem ECC, clusters × 1056 é com ECC (32 MB com ECC
dá exatamente 33 MB). Ao trazer: a página 1 vira 0xFF (o PCSX2 guarda 8 bytes dele em 0x210 sem refazer o ECC), e o ECC
só é conferido nas páginas que têm conteúdo (superbloco, FAT indireta, FAT, clusters com dono), menos a página 1. Erro de
ECC numa página usada recusa, sem tentar corrigir. Cartão recém-criado pelo PCSX2 (tudo 0xFF) não foi formatado: a
mensagem manda salvar uma vez no emulador. Só 8, 16, 32 e 64 MB. Ao levar: página toda 0xFF ganha sobra 0xFF; as outras,
12 bytes de ECC e 4 zeros.

## Decisões da sessão (17/12/2026)

Dúvidas que o desenho não fechou, resolvidas pela proposta dele ou pelo mais seguro; todas anotadas também no desenho.

- **Botão no título da lista do pendrive**, não na fileira de cima: lá ele fazia os botões quebrarem linha na janela de
  1240 px e a tela passava a rolar (`GamesLayoutTests`). Teste novo: o título da lista não é cortado pelos botões.
- **Espaço não entra** em nome de save nem de arquivo de save (o desenho diz "ASCII visíveis").
- `.psu` com entrada apagada dentro é recusado como estragado.
- A entrada `..` da pasta de um save importado vai com modo 0x8427, tamanho 0, cluster 0 (como o teste do plano).
  **Confirmar no PS2.**
- `.max` adiado (Task 10): o filtro de Importar é só `*.psu` e o erro de arquivo desconhecido diz "Use um arquivo .psu.".
- Superbloco: a raiz tem de estar no cluster 0, e da versão só se confere "1.2.0.0" (7 bytes).
- Arquivo solto na raiz do cartão (fora de pasta): guardado e respeitado, não listado; com defeito, o cartão fica só leitura.
- Voltar ao anterior **não** desfaz sozinho uma troca parada: a próxima vez termina. Para isso o `StoreStep` ganhou
  `RestoreCurrentAside` e `RestorePreviousBack`, além dos cinco do plano.
- **Levar para o PCSX2** fica desligado num cartão com save com defeito ou gravação interrompida (não converte).
- **Trazer do PCSX2**: nome sugerido a partir do arquivo, sem acento e sem símbolo, até 31 letras; "Cartao" se não sobrar nada.
  O arquivo do PCSX2 é só lido, até 69.206.016 bytes (64 MB com ECC).
- A conta de espaço livre não desconta o `.bin.anterior` velho que será apagado (pede um pouco a mais, nunca a menos).

## Correções da revisão (17/12/2026)

- O `.anterior` velho só sai depois de o cartão novo estar no lugar e relido (antes era apagado antes da troca).
- Troca parada + nova importação não deixa mais os três arquivos sem saída (tabela acima).
- Importar recusa um save cujo nome já é de um **arquivo solto** na raiz do cartão (`NameTakenByFile`).
- Exportar confere o `.psu` sem a regra de nomes da importação: nome com espaço ou de 32 letras, que o console grava,
  sai certo. O nome sugerido não é nome reservado do Windows (`CON.psu` vira `_CON.psu`).
- **Levar para o PCSX2** compara sem a página 1 (que a leitura do arquivo do PCSX2 sempre apaga).
- Na Release, `Mc_ErrCardDamaged` e `Mc_ErrHasDamagedSaves` têm versões `…Read` que não mandam clicar em botão
  escondido; **Levar para o PCSX2…** desligado diz o motivo.
- Cartão de PS1 (128 KB) ao trazer dá `Ps1Card`. A conferência do cartão montado na memória falhar dá `CheckFailed`, com
  frase própria (nada foi gravado; a porta USB não tem culpa).
- A lista de blocos ruins continua com 32 entradas, como o superbloco: o SDK só usa 16, e ler as 32 é mais cuidadoso.
- O formato (ECC, entrada `..`, alocação) foi conferido contra o ps2sdk **por leitura do código**, não no console.

## O que não foi provado

- Nenhum cartão escrito pelo programa foi aberto num PS2, no wLaunchELF nem no PCSX2.
- Nenhum cartão que um console usou foi lido (não há amostra: o roteiro diz como obter).
- O ECC foi conferido contra a fórmula do desenho e três vetores feitos à mão, não contra um arquivo do PCSX2.
- `.max` não existe ainda.
