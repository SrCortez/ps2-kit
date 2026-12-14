# Sobre, versão e pacote para o site

## Como mudar a versão

1. Troque `<Version>` no `Directory.Build.props`, na raiz. É o único lugar: vale para o App e para o Core, e nenhum
   `.csproj` deve ter `<Version>` próprio (um teste reprova). A tela Sobre, o registro de erros e "Copiar detalhes" leem
   esse número.
2. Acrescente **no topo** de `docs/site/novidades.md` (acima da entrada anterior) uma entrada que comece com
   `## <versão> — <data>`, com o que mudou em linguagem de usuário. O `empacotar.ps1` recusa o pacote se a primeira linha
   que começa com `## ` não for dessa versão, e um teste (`PackageScriptTests`) reprova o mesmo.
3. Se a versão passar a `1.0.0` (primeiro lançamento no site), troque também o texto da página de download, se citar a
   versão.

## Como gerar o pacote

```
.\scripts\empacotar.ps1
```

O script recusa o pacote, dizendo o que fazer, quando há mudança sem commit (`git status --porcelain` não vazio) ou
quando um `.csproj` tem versão diferente da do `Directory.Build.props`. `-Forcar` pula as duas conferências; serve só
para ensaio, e esse pacote não deve ir para o site. Se o `dotnet publish` falhar, a pasta temporária é apagada.

Faz `dotnet publish` (pelo `publicar.ps1`, numa pasta temporária), e deixa em `publish\site\`:

- `PS2-Kit-<versão>-win-x64.zip` (com a pasta `PS2 Kit` dentro, sem a pasta `dados`);
- `PS2-Kit-<versão>-win-x64.zip.sha256` (`<soma em minúsculas>  <nome do zip>`);
- `novidades.md` e `pagina-de-download.md` (cópias de `docs/site`).

Nada é enviado a lugar nenhum: quem publica sobe esses arquivos no site, à mão. Um zip do mesmo nome é sobrescrito.

## O que conferir antes de subir

0. **Versão de testes.** A `0.9.0` sai marcada como "versão de testes" (em `novidades.md` e na página de download) porque
   nada foi conferido num pendrive real formatado pelo PS2 Kit nem num PS2/PS3. Só publique uma versão **sem** essa marca
   depois que os testes manuais em aparelho de verdade passarem (pendrive real, jogo aberto no PS2 pelo OPL, PS1 pelo
   POPStarter, perfil do PS3) e tirar a marca dos dois textos.
1. `dotnet build PS2Kit.sln` sem avisos e `dotnet test PS2Kit.sln` verde.
2. Extraia o zip numa pasta nova e abra o `PS2 Kit.exe` **dali** (não da pasta de desenvolvimento): a janela abre, e
   **Configurações → Sobre** mostra a versão certa.
3. Confira a soma: `Get-FileHash .\PS2-Kit-<versão>-win-x64.zip -Algorithm SHA256` deve ser igual ao `.sha256`.
4. Confira que não há pasta `dados` dentro do zip e que `LEIA-ME.txt` e `LICENCAS.txt` estão ao lado do `.exe`.
5. **Licenças ainda não conferidas.** As fontes abaixo aparecem no Sobre como "licença não conferida". Confira cada uma
   no repositório de origem antes de publicar e, se achar a licença, ponha-a no arquivo da lista
   (`apps-sources.json`, `art-sources.json`, `ps1-sources.json` ou `cheat-sources.json`, em `src/PS2Kit.Core`):
   - **POPStarter** (ConzZah, fãs do POPStarter): `github.com/ConzZah/POPSicle`;
   - **usbd.irx e usbhdfsd.irx** (PS2SDK/ps2dev, espelho de IceWeedo): `github.com/IceWeedo/PS2BBL-OpenTuna-Update-Pack`;
   - **Artes de PS2 e de PS1 e base de nomes** (Luden02): `github.com/Luden02/psx-ps2-opl-art-database`;
   - **Capa de reserva de PS2** (xlenore): `github.com/xlenore/ps2-covers`;
   - **Cheats de tela larga**: sem licença declarada, uso autorizado em 14/12/2026; veja se a coleção passou a ter licença;
   - **wLaunchELF** aparece como "sem licença declarada" (`github.com/ps2homebrew/wLaunchELF`): confirme se continua assim.

   A lista exata do que o programa mostra sai de `Credits.Downloaded()`: se mudar uma fonte, esta lista muda sozinha.
6. Texto da página de download e novidades relidos (links, versão, data).

## Como montar o repositório público

O código é publicado como um repositório **novo, com um commit inicial único**, sem o histórico e sem os documentos
internos do repositório de trabalho (planos, registros de execução, medições brutas, auditorias). O repositório de
trabalho continua existindo, privado, com tudo.

```
.\scripts\exportar-publico.ps1 -Destino "<pasta nova, fora do repositório>"
```

O script (que fica só no repositório de trabalho) recusa a pasta que já tem arquivos ou que fica dentro do repositório,
e recusa exportar com mudança sem commit (`-Forcar` pula essa conferência, só para ensaio). Ele copia os arquivos que
estão no git, menos a lista de internos que está no começo dele, e depois **confere a cópia**: se achar o nome ou o
e-mail do autor (lidos do `git config`), caminho ou nome da máquina, referência a documento interno ou link Markdown
que aponta para arquivo que não foi junto, lista `arquivo:linha` e falha. Os recados de decisão pendente só geram
aviso.

Ele **não** roda `git init`, não cria repositório e não envia nada: no fim imprime os próximos passos (conferir com
`dotnet build` e `dotnet test` dentro da cópia, usar o e-mail `noreply` do GitHub, primeiro commit, criar o repositório
vazio e enviar). Documento interno novo entra na lista de internos do script; um teste
(`PublicExportScriptTests`) reprova se uma entrada da lista deixar de existir.
