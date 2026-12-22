# Cartões de avaliação da Etapa 9 (mais formatos e conferência com o Redump)

Escritos em 17/12/2026, no formato do registro interno de ferramentas avaliadas do projeto. Base: o desenho documento interno do projeto.

Como foi conferido: a API pública da SharpCompress 0.50.12 foi lida por reflexão num projeto descartável fora do
repositório (tipos `SevenZipArchive`, `SevenZipEntry`, `SevenZipWriter`, `IEntry.Crc`, `IEntry.IsEncrypted`,
`CryptographicException`). As páginas do Redump foram lidas em 17/12/2026: `https://redump.info/about`,
`https://redump.info/robots.txt`, `https://redump.info/downloads` e `https://wiki.redump.info/Redump:_Disclaimer`.
**Nenhuma lista do Redump foi baixada** e nenhum jogo foi usado.

## PS2 Kit: mais formatos de entrada — 2026-12-17

### 🟢 SharpCompress (`adamhathcock/sharpcompress`, NuGet v0.50.12) — uso novo: ler a ISO de dentro de um `.7z`, sem extrair
| Campo | Conteúdo |
|---|---|
| **URL** | https://github.com/adamhathcock/sharpcompress · NuGet `SharpCompress` **0.50.12**, a mesma versão já fixada no cartão de 05/12/2026. Nenhuma versão nova entra. |
| **O que é** | O mesmo cartão 🟢 de 05/12/2026 (MIT, só código gerenciado). Este cartão só acrescenta um uso. |
| **Como funciona** | `SevenZipArchive.OpenArchive(caminho)` → `Entries` → escolhe a única entrada `.iso` → `OpenEntryStream()`, lido **só para a frente** e **só de forma síncrona**. O PS2 Kit embrulha essa leitura em `PackageIsoStream`, que finge a busca (guarda os primeiros 4 MiB, reabre a entrada para voltar), nunca lê além do tamanho declarado e confere o CRC-32 com código próprio quando a leitura vai do primeiro ao último byte. Nos testes, os `.7z` são gerados pelo `SevenZipWriter` da própria biblioteca, numa pasta temporária. |
| **Aplicável?** | Sim: Etapa 9 do PS2 Kit, "ISO dentro de `.7z`" na tela Jogos. O `.zip` usa o `System.IO.Compression` do .NET, não esta biblioteca. |
| **Veredito** | 🟢 **Usar também para ler jogos dentro de `.7z`** (2026-12-17). Sem troca de versão. O crédito na tela Sobre passa a dizer "abre os arquivos .7z dos apps e dos jogos". |
| **Motivo** | 1) A biblioteca já está no programa, com licença MIT e crédito; o uso novo não muda licença nem tamanho. 2) Escrever um leitor de LZMA próprio custaria semanas; chamar o 7-Zip instalado falharia em quem não o tem. 3) Cuidados, todos no código do PS2 Kit: **nunca** usar a leitura assíncrona (o próprio código dela avisa de defeito no LZMA assíncrono; `PackageIsoStream` só implementa `Read`); nunca ler além do tamanho declarado da entrada (defesa contra arquivo que se expande sem fim); tamanho máximo de 9.000.000.000 bytes; o nome da entrada **nunca vira caminho** (nada é extraído no disco); pacote com senha (`IsEncrypted` ou `CryptographicException`), danificado (`SharpCompressException`, `InvalidDataException`) e falta de memória viram mensagens que mandam extrair. 4) Limite conhecido: num `.7z` sólido com arquivos antes da ISO, cada abertura passa por eles; funciona, só demora. Velocidade em DVD real: **não medida** (fica no roteiro). |

## PS2 Kit: conferir a cópia com o Redump — 2026-12-17

### 🟢 Redump (redump.info) — ler a lista do PlayStation 2 que a pessoa baixa no site; o programa nunca baixa nada de lá
| Campo | Conteúdo |
|---|---|
| **URL** | https://redump.info (o endereço antigo, redump.org, não é usado). Página de downloads: https://redump.info/downloads — em 17/12/2026 lista "Sony PlayStation 2" com **Datfile** e **Cuesheets** (versão de 2026-12-17). |
| **O que é** | Banco de dados de preservação de discos: registra, para cada disco original, o tamanho e as somas (CRC-32, MD5, SHA-1) da imagem feita com o método deles. Não guarda jogos. A página "About" diz que esses dados são considerados de domínio público, para uso como cada um quiser (lido em 17/12/2026). |
| **Como funciona** | A lista ("datfile") é um XML exportado do banco ("A .dat file is an XML export…", página About). A pessoa baixa pelo navegador e escolhe o arquivo em **Conferir cópia**; o PS2 Kit lê com `XmlReader` (sem DTD, sem buscar nada fora), guarda uma cópia em `dados\redump\ps2.dat` e procura o MD5 que a janela já calculou. Formato exato (nome do cabeçalho, atributos de `rom`, se vem em `.zip`): **não conferido no arquivo real**; o programa aceita `.dat`, `.xml` ou `.zip` com um só deles, e confere que o cabeçalho cita "PlayStation 2". |
| **Aplicável?** | Sim: Etapa 9, parte 3, só como comparação local de MD5. Jogo de CD: a lista do PS2 também tem "Cuesheets", sinal de que os CDs estão guardados como `.bin`/`.cue` de 2352 bytes por setor; a ISO de 2048 nunca bate. Por isso jogo de CD sem acerto recebe "não dá para comparar", nunca "diferente". |
| **Veredito** | 🟢 **Usar a lista escolhida pela pessoa; o programa não baixa** (2026-12-17). O botão só abre a página de downloads no navegador. Baixar por um clique (Task 9 do plano) **não entra**: o `robots.txt` pede que robôs não acessem `/datfile/` e `/downloads/database`, e não há autorização escrita do Redump. Nenhum dado do Redump entra no repositório nem nos testes (os testes usam XML com nomes e somas inventados). |
| **Motivo** | 1) Dados declarados de domínio público pelo próprio projeto. 2) O aviso legal da wiki (texto vindo do No-Intro) trata de marcas, de não hospedar jogos e de ausência de garantia; não proíbe usar as listas. 3) A pessoa baixa pelo navegador, uma vez: respeita o `robots.txt`, dispensa permissão e não põe rede nova no programa. 4) Riscos: o site mudar de endereço ou de formato (só o botão que abre a página fica velho; a lista que a pessoa trouxe continua lida); entender "diferente" como "ruim" (os textos dizem que tradução e modificação mudam o MD5 e que isso não quer dizer que o jogo não funciona). 5) A mesma página tem um datfile de **BIOS** do PS2: o PS2 Kit não lê, não cita e não pede esse arquivo. |
