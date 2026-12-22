# Interface do PS2 Kit — regras para a próxima tela

Para quem vai construir uma tela nova (ou mexer numa existente). Escrito depois da revisão geral da interface
(05–06/12/2026). Aqui ficam só as **regras** e os **aprendizados**. Tudo vale também para janelas
(diálogos).

## 1. Tema: tokens, nunca números soltos

Arquivos: `src/PS2Kit.App/Themes/` (`Tokens.xaml`, `Colors.Light.xaml`, `Colors.HighContrast.xaml`, `Controls.xaml`,
`ThemeManager.cs`).

- **Letra:** só os quatro degraus `FontSizeSmall` (12), `FontSizeBody` (14), `FontSizeTitle` (18), `FontSizeHero` (24).
  Nenhum `FontSize="13"` na tela. Há um teste que reprova.
- **Espaço:** só `SpaceS` (4), `SpaceM` (8), `SpaceL` (16) (e as versões `…Size`, em número, para larguras). Margens
  maiores se montam com esses degraus.
- **Cor:** só `{DynamicResource BrushXxx}` (texto, fundo, borda, acento, erro, aviso, sucesso…). Nenhum `#RRGGBB` na tela,
  nenhum `StaticResource` para cor (senão o Alto Contraste não troca). O teste confere as duas coisas. As duas listas de
  cores (`Colors.Light` e `Colors.HighContrast`) têm de ter **as mesmas chaves**; criou cor nova, cria nas duas.
- **Alto Contraste do Windows:** o `ThemeManager` troca o dicionário de cores ao abrir e quando o Windows muda. Em Alto
  Contraste os tokens viram cores do sistema. Seleção nunca depende só de cor de fundo: tem borda ou anel de foco.
- **Controles:** TextBox, ComboBox, CheckBox, RadioButton, Expander, ListBox, ScrollBar, DataGrid, ToolTip e botões já
  têm estilo implícito. Não crie estilo local para o mesmo controle; se faltar algo, ajuste `Controls.xaml`.
  Estilos nomeados: `PrimaryButton` (azul), `DangerButton` (vermelho), `LinkButton`, `NavButton`, `Card`, `PageTitle`,
  `SectionTitle`, `Muted`, e as faixas abaixo.
- **Foco visível** em tudo que recebe teclado (anel duplo, escuro por fora e claro por dentro, serve no botão azul). Não
  tire o `FocusVisualStyle`.
- Continua **só claro**; sem tema escuro. A arte do ícone (`Assets/IconDrawing.xaml`) é a única exceção de cor fixa.

### Faixas (banners)

`InfoBanner`, `WarningBanner`, `ErrorBanner`, `SuccessBanner`: uma faixa por situação, no topo da área que ela explica.
Use faixa para **o que o usuário precisa saber agora e já pode agir** (pendrive cheio, falta escolher a pasta). Faixa não
é registro: o que for inesperado vai para a janela de erro (seção 2).

## 2. Erros: uma janela só

Arquivos: `Errors/` (`ErrorInfo`, `ErrorText`, `ErrorLog`, `ErrorReporter`) e `Views/ErrorDialog`.

- **`ErrorInfo`** tem quatro partes: **O que houve**, **O que está a salvo**, **O que fazer**, **Detalhes** (o texto
  cru, recolhido). A janela tem **Copiar detalhes** e **Abrir pasta do registro**.
- **`ErrorText.For(exceção, contexto)`** traduz a exceção conhecida (disco cheio, sem permissão, arquivo em uso,
  pendrive removido, caminho longo, internet…) para pt-BR com o que fazer. Exceção desconhecida vira o texto genérico, e o
  texto cru vai só para os Detalhes.
- **`ErrorReporter`** é o jeito de ViewModel falar de erro. Nunca escreva `e.Message` na tela. O teste
  `NoRawExceptionTextTests` varre **todo** `src/PS2Kit.App` atrás de qualquer `algo.Message` (qualquer nome de variável) e só
  aceita os lugares da lista `Allowed`, cada um com o motivo (o tradutor, os Detalhes, textos nossos do Core; o
  `FormatViewModel`, da formatação, inteiro, por regra do projeto). Lugar novo: passe pelo `ErrorReporter` ou registre o motivo.
  - `ErrorReporter.Show(dialogs, e, o que fazia)` — abre a **janela** e grava no registro. Para erro **inesperado** ou
    que perdeu trabalho.
  - `ErrorReporter.Banner(e, texto)` — devolve o texto da **faixa** (e grava no registro). Para erro **esperado** do dia
    a dia (pendrive cheio, pasta sem acesso).
  - `ErrorReporter.BannerOrWindow(dialogs, e, texto)` — faixa para as causas comuns de leitura (disco, acesso, recusa
    nossa); qualquer outra abre a janela também.
  - `ErrorReporter.Banner(e, texto, out info)` — igual à faixa, e devolve o `ErrorInfo` para uma linha de resultado
    mostrar **Ver detalhes** (abre a mesma janela).
- **Janela × faixa × linha "Ver detalhes":** *janela* = algo que ninguém esperava ou que deixou a operação pela metade;
  *faixa* = condição esperada que a pessoa resolve na própria tela; *linha com "Ver detalhes"* = um item entre vários
  (um jogo da fila, um app) que falhou sem parar o resto — o texto curto fica na linha e o completo na janela.
- **"O que fazer" nunca é texto em inglês da biblioteca** (veja Aprendizados). Só texto nosso entra ali.
- O registro é `log/erros.log` (mesma pasta do `discos.log`), UTF-8, troca para `erros.1.log` acima de 1 MB. Gravar o
  registro **nunca** pode derrubar a operação.
- Cancelar pelo usuário não é erro: sem janela, sem registro.

## 3. Progresso, tempo restante e barra de tarefas

Arquivos: `Progress/` (`ProgressEta`, `OperationProgress`, `ITaskbarProgress`, `TaskbarProgress`) e `Views/ProgressPanel`.

- **`ProgressPanel`** é o painel único: título, barra, "x de y", velocidade, **tempo restante** e Cancelar. Telas novas
  usam ele; não monte barra própria.
- **Tempo restante (`ProgressEta`):** só aparece **depois de 3 s** de medida **e quando a velocidade está estável**;
  a média é **ponderada pelo tempo**, não por número de relatórios (relatório mais frequente não pode pesar mais). Texto
  arredondado ("cerca de 2 min"), nunca "0 s" nem número que pula. Sem medida honesta, não mostra nada.
- **Sem medida** (ler pendrive, ler ISOs, criar cartão de memória virtual, carregar acervo): barra contínua
  (`Indeterminate`) e o que está fazendo, sem tempo restante inventado.
- **Barra de tarefas do Windows:** cada operação longa cria **um** `OperationProgress`; ele fala com o
  `ITaskbarProgress`. A posse é de **quem começou por último**: o `Finish` de uma operação antiga não apaga a barra de
  uma nova, e um erro antigo não limpa a barra de uma operação mais nova. Verde = andando; contínua = sem medida; vermelha
  = erro (fica uns segundos); amarela existe no desenho, mas **nenhuma operação do programa pausa hoje**, então nunca
  aparece. Termine **sempre** com `Finish()` (num `finally`) ou `FailAsync()`.
- **Relatório atrasado:** um relatório que chega depois da operação terminar não pode mexer na barra de outra
  operação — compare a operação (`ReferenceEquals`) antes de aplicar.
- **Fechar a janela no meio de um trabalho** (`MainViewModel.AllowsClosing` / `CloseStopQuestion`): formatar e testar
  seguram a janela; fila de cópia e conversão ISO↔ZSO (pendrive ou acervo) perguntam, **cancelam e esperam a limpeza** antes
  de fechar (`StopForClosingAsync`); o que não tem cancelar (baixar capas, renomear, apagar, sobras, cartão de memória,
  organizar o acervo, gravar app, trabalho do Atualizar pendrive) só pergunta. Operação nova que grava entra numa dessas listas.
- **Cancelar:** nos Apps só vale **durante o download**, onde parar não deixa nada pela metade (nada vai para o cache sem
  conferir tamanho e SHA-256); **nunca no meio da gravação** no pendrive. Onde o cancelar já existia (fila de cópia), ele
  limpa os `.part`. Cancelar não gera janela de erro, não grava registro e limpa a barra de tarefas.

## 4. Listas vazias e botões desabilitados

- **Lista vazia diz o que fazer.** Cada lista tem um `…EmptyText` no ViewModel (arquivo `*.Reasons.cs` da tela), mostrado
  por cima da lista enquanto ela está vazia, com texto diferente por situação ("sem pendrive escolhido", "busca sem
  resultado", "filtro sem resultado"). Texto sempre diz o próximo passo.
- **Botão desabilitado diz por quê.** Cada comando principal tem um `<Ação>DisabledReason` no ViewModel e a view liga com
  `ToolTipService.ShowOnDisabled="True" views:DisabledReason.Text="{Binding …}"` (a dica aparece mesmo desabilitado e
  devolve a dica antiga quando habilita). Os motivos repetidos ficam no resx como `Reason_*`.
- **Uma fonte só:** o motivo segue **as mesmas condições** do `CanExecute`. Existe teste que confere cada par (motivo ×
  comando) em quatro situações; ao criar comando novo, entre no teste.
- Um `ToolTip` ligado por binding junto com `DisabledReason` volta **ligado** quando o motivo some (corrigido na Etapa 3, para o
  botão "Converter ISO ↔ ZSO…" / "Voltar para ISO…", cujo texto e dica seguem o jogo escolhido; antes a troca se perdia).
- Janela "Consertar a lista de jogos em partes" (`UlRepairDialog`, Etapa 3): é a simulação. Cancelar é o botão padrão e o
  Esc; "Gravar a lista" não pergunta de novo e só liga quando a simulação não tem recusa. Caixa e nome em coluna de modelo
  (um clique), nome da linha em `AutomationProperties.Name`, `WorkAreaFit.Mode="Contain"`. Abre sobre o Verificar pendrive
  quando vem do Corrigir (o `DialogService.Owner` escolhe a janela ativa).
- Configurações: os botões do acervo (Escolher pasta, Organizar, Desfazer, Desfazer conversão, Apagar sobras) têm motivo em
  `SettingsViewModel.Reasons.cs`; X e Y do vídeo (Configurar jogo) só aceitam número de -100 a 100 e dizem isso na janela.
- Configurações: "Converter ZSO para ISO…" usa `ZsoDisabledReason` (o texto de `ZsoCountText` quando não há ZSO), faixa de
  sobras com **Apagar sobras** e `ProgressPanel` só durante a conversão (`docs/acervo-zso.md`).

## 5. Atalhos e teclas de acesso

- **F5** = Atualizar. **Ctrl+O** = Adicionar arquivos (aba Jogos). Ligados no `MainWindow` e no `MainViewModel`.
- **Teclas de acesso (sublinhado) só funcionam com Alt.** O `AccessKeyGuard` garante isso (o WPF dispara tecla de acesso
  sem Alt quando o foco não está num campo de texto: apertar "p" com a lista de jogos selecionada não pode fazer nada). **Enter (padrão) e Esc (cancelar) são teclas de acesso do WPF e passam sempre**, senão nenhum diálogo fecharia pelo teclado.
- **Botão perigoso não tem tecla de acesso**: o vermelho "Começar" (formatar) e os de apagar nunca levam `_` (o teste de
  teclas de acesso em `LayoutTests` lista as chaves; botão novo de apagar entra na lista).
- **Leitor de tela:** botão só com símbolo (✕, ◀, ▶, ↑, ↓) leva `AutomationProperties.Name` (há teste); texto de resultado
  que muda sozinho leva `NotifyOnTargetUpdated=True` + `Binding.TargetUpdated="OnSpoken"` + `AutomationProperties.LiveSetting`
  (o `LiveSetting` sozinho não fala nada no WPF). Coluna de marcar é `DataGridTemplateColumn` com `CheckBox` (um clique),
  nunca `DataGridCheckBoxColumn`.
- **Delete nunca apaga** jogo (nem nada). Apagar é sempre botão + confirmação.
- Teclas de acesso novas: confira que não repetem outra na mesma tela.

## 6. Layout

- **Janela e diálogos cabem na área de trabalho da tela onde estão** (não da principal): `views:WorkAreaFit.Mode="Contain"`
  no diálogo e `Center` na janela principal. Isso também cobre a janela montada em código (`DialogService`). Escreva
  `MinWidth/MinHeight` reais; o `WorkAreaFit` limita o máximo dos diálogos. Na janela principal (`Center`) ele **não** grava
  máximo: só reduz o tamanho inicial e o mínimo à área útil, para a janela poder crescer num monitor maior ou maximizada.
- **Sem rolagem dentro de rolagem** (a roda do mouse "prende"). A tela inteira rola, **ou** a lista rola, nunca as duas.
  Um teste varre as telas. Lista que não deve rolar usa template sem rolagem; só desligar a barra com
  `ScrollViewer.VerticalScrollBarVisibility="Disabled"` **não basta** (o ScrollViewer interno ainda engole a roda): use
  `views:PassWheelToParent.Enabled="True"`, que repassa a roda para a tela.
- **Rodapé de ação sempre visível:** na aba Jogos a barra de baixo (fila, Cancelar, **Adicionar ao pendrive**) fica
  encaixada embaixo (`DockPanel.Dock="Bottom"` vem antes das listas no `DockPanel`), então ninguém a empurra para fora da
  tela. As opções de gravação ficam num `Expander` fechado, com o resumo das escolhas no cabeçalho.
- **Aba Jogos em janela baixa (07/12/2026):** o miolo (cabeçalho, opções e as duas listas) fica num único `ScrollViewer`
  (`MiddleScroll`). `GamesView.FitLists` (code-behind, a cada passada de layout) dá às listas a altura que sobra, repartida
  1,5 : 1; quando não sobra o bastante, cada lista mantém o mínimo **cabeçalho + 2 linhas** (`InstalledListMin`,
  `PendingListMin`; a lista "Para adicionar" vazia só precisa caber o texto), a frase sob o título some e, se ainda faltar,
  **o miolo inteiro rola**. Números medidos: 1240×820 e maiores não rolam; 1366×768 a 100 % não rola com a lista "Para
  adicionar" vazia e rola pouco com jogos nela; 1366×768 a 125 % (1093×576) e o mínimo 1000×560 rolam. O painel do jogo
  escolhido (capa e disco) **não tem rolagem própria**: os textos ficam em uma linha (o caminho inteiro está na dica) e a
  capa encolhe para caber. As duas tabelas usam `PassWheelToParent`, que agora só repassa a roda quando a lista não tem
  mais o que rolar naquele sentido (lista que ainda rola fica com a roda). Teste: `GamesLayoutTests`.
- **Uma orientação por tela:** com nenhum pendrive escolhido, quem diz "Escolha o pendrive…" é a lista vazia da própria
  tela (Jogos, Apps, Temas); a `DriveBarView` dessas telas vem com `ShowPickHint="False"` e a linha de mensagem fica vazia. Em
  Atualizar pendrive, que não tem lista, a frase da barra continua.
- **Larguras:** coluna de tabela é `Auto` com `MinWidth`; cabeçalho de seção que pode ficar largo vai num `WrapPanel`.
  Mensagem livre num diálogo vai num `ScrollViewer` com `MaxHeight`.
- **DPI:** `app.manifest` declara PerMonitorV2; mover a janela entre telas de escala diferente reajusta sozinho.
- Teste de layout de verdade (Measure/Arrange) existe em `LayoutTests.cs`; ele **não** substitui olhar a tela
  em 1366×768.

## 7. Textos: tudo no resx

- Todo texto que o usuário lê está em `src/PS2Kit.App/Strings.resx` e é usado por `{x:Static app:Strings.Chave}` no
  XAML (declare `xmlns:app="clr-namespace:PS2Kit.App"`) ou por `Strings.Chave` no código. A classe `Strings` é gerada no
  build.
- O teste `NoLiteralTextTests` varre **todo** XAML de `src/PS2Kit.App` (`Text`, `Content`, `Header`, `ToolTip`, `Title`,
  `AutomationProperties.Name`, texto de `TextBlock`/`Run`, e `Setter` de `ToolTip`). Aceita só `{x:Static …}`, `{Binding …}`,
  recursos, vazio e **símbolos sem letra** ("…", "—", "×", números). A única exceção permitida é `Assets/IconDrawing.xaml`
  (arte do ícone, sem texto de tela); nenhuma outra. Cuidado com `StringFormat='texto {0}'`: o texto também vai para o resx (`StringFormat={x:Static …}`).
- O nome **"PS2 Kit"** vem de `Strings.App_Title` (título de janelas e de caixas de mensagem).
- Convenção de chave: `Tela_Assunto` (`Games_…`, `Apps_…`, `Client_…`, `Reason_…`, `Error_…`). Dica de botão termina em
  `Tip`. Um texto repetido reaproveita a chave existente.
- Português do Brasil, sem jargão, frase que diz o que fazer. Comentários e nomes no código em inglês.

## 8. Receita para uma tela nova

1. XAML só com tokens, estilos e `{x:Static app:Strings.…}`.
2. ViewModel com `…EmptyText` para cada lista e `<Ação>DisabledReason` para cada comando principal (e teste de par).
3. Erro inesperado → `ErrorReporter.Show`; erro esperado → faixa; item de lista → "Ver detalhes".
4. Operação longa → `OperationProgress` + `ProgressPanel`, `Finish()` em `finally`, cancelar só onde é seguro.
5. Diálogo → `WorkAreaFit.Mode="Contain"`, `MinWidth/MinHeight`, sem rolagem aninhada.
6. Rode `dotnet test`; depois olhe a tela em 1366×768 e 1920×1080 e com Alto Contraste ligado.

## Aprendizados (revisões da interface)

- **Tecla de acesso dispara sem Alt.** Por padrão o WPF aciona `_Botão` ao apertar só a letra quando o foco não está num
  campo de texto. Com uma lista de jogos focada, "p" podia acionar um botão. O `AccessKeyGuard` exige Alt; teste
  cobre. Efeito colateral conhecido: Alt solto e depois a letra não funciona (não há menu hoje).
- **Cancelar só no download, nunca no meio de uma gravação.** Cancelar a gravação deixaria arquivo pela metade; o download
  é seguro porque só entra no cache depois de conferir tamanho e SHA-256.
- **Tempo restante ponderado pelo tempo.** Média por relatório fazia o número depender de quantas vezes a cópia avisava;
  o certo é média pelo relógio, só depois de 3 s e só com velocidade estável.
- **Armadilha da área de trabalho do monitor principal.** `SystemParameters.WorkArea` é sempre do monitor principal.
  Diálogo aberto em segunda tela precisa da área do monitor onde ele está (`WorkAreaFit.WorkAreaOf`, com DPI), senão
  fica cortado ou fora da tela.
- **Texto de exceção da biblioteca (BCL) em inglês nunca vai em "O que fazer".** `InvalidOperationException` e
  `InvalidDataException` da própria .NET/WPF dizem "Collection was modified…". Só exceções **nossas** (do Core) usam a
  própria mensagem; o resto recebe o conselho genérico e o texto cru vai para os Detalhes.
- **Alto Contraste e seleção.** Cor de seleção que só troca o fundo fica ilegível quando o texto tem cor explícita
  (`Muted`). No Alto Contraste confira sempre texto sobre seleção nas duas variações (preto e branco) e use borda/anel
  para mostrar a seleção.
- **Quem cria o relatório de erro não pode falhar.** O que monta o `ErrorLog` e a janela fica dentro do `try`; se o
  próprio registro falhar, cai numa caixa simples, nunca numa segunda exceção.
- **Dono da barra de tarefas.** Duas operações ao mesmo tempo: a mais nova manda; um `Finish` atrasado da antiga não
  limpa a nova.
- **Falha no meio de um fluxo também vira vermelho.** Preencha o motivo da falha **antes** de chamar `Finish()` no
  `finally`, senão a barra apenas apaga em vez de ficar vermelha.
- **Teste de layout por Measure/Arrange usa medidas supostas** do cromo da janela (barra de título, faixa da unidade).
  Se o `MainWindow` mudar, ajuste o teste.
- **Cartão escondido some do teste.** Opções dentro de `Expander` fechado precisam mostrar um resumo no cabeçalho, senão o
  usuário grava sem ver a escolha.
