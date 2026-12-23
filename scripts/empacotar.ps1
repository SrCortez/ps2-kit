# Monta o pacote que vai para o site: zip com nome e versao, soma SHA-256 e os textos do site.
# Uso: .\scripts\empacotar.ps1           -> publish\site
#      .\scripts\empacotar.ps1 -Forcar   -> empacota mesmo com mudancas sem commit ou versoes diferentes (so para ensaio)
# Nada e enviado a lugar nenhum: voce sobe os arquivos de publish\site no site.
# Antes: mude a versao no Directory.Build.props e acrescente a entrada no topo de docs\site\novidades.md (docs\sobre-e-pacote.md).
# Texto sem acento de proposito: o PowerShell 5.1 le .ps1 sem BOM como ANSI.
param([switch]$Forcar)

$ErrorActionPreference = 'Stop'

$raiz = Split-Path $PSScriptRoot -Parent
$props = Join-Path $raiz 'Directory.Build.props'
$novidades = Join-Path $raiz 'docs\site\novidades.md'
$paginaDownload = Join-Path $raiz 'docs\site\pagina-de-download.md'

# A versao fica num lugar so: Directory.Build.props (vale para o App e para o Core).
[xml]$projeto = Get-Content -LiteralPath $props -Raw
$versao = ($projeto.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $versao) { throw 'Nao achei a versao (<Version>) no Directory.Build.props, na raiz do repositorio.' }
$versao = $versao.Trim()

$comoForcar = 'Para empacotar assim mesmo, so para ensaio (nao suba esse pacote no site): .\scripts\empacotar.ps1 -Forcar'
if (-not $Forcar) {
    # Um .csproj com <Version> proprio passa por cima do Directory.Build.props: o App e o Core sairiam com versoes diferentes.
    Get-ChildItem -LiteralPath (Join-Path $raiz 'src') -Recurse -Filter *.csproj | ForEach-Object {
        [xml]$outro = Get-Content -LiteralPath $_.FullName -Raw
        $propria = ($outro.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
        if ($propria -and $propria.Trim() -ne $versao) {
            throw "O projeto $($_.Name) tem a versao $($propria.Trim()), diferente da $versao do Directory.Build.props. Apague a linha <Version> desse .csproj (a versao fica so no Directory.Build.props) e rode de novo. $comoForcar"
        }
    }

    # O pacote do site tem de sair de codigo que esta no git: com mudanca sem commit, ninguem consegue refazer o mesmo zip depois.
    $git = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $git) { throw "Nao achei o git para conferir se ha mudancas sem commit. Abra um terminal que tenha o git e rode de novo. $comoForcar" }
    $mudancas = @(& $git -C $raiz status --porcelain)
    if ($LASTEXITCODE -ne 0) { throw "O git nao conseguiu ler o estado do repositorio. Rode 'git status' na pasta do projeto, resolva o que ele disser e rode de novo. $comoForcar" }
    if ($mudancas.Count -gt 0) {
        $lista = ($mudancas | Select-Object -First 10) -join "`n  "
        throw "Ha mudancas sem commit, e o pacote do site tem de sair de codigo que esta no git:`n  $lista`nFaca o commit (ou desfaca as mudancas) e rode de novo. $comoForcar"
    }
}

# O que vai para o site e para dentro do zip nao pode levar recado interno ("TODO(dono)"): e decisao que ainda falta.
if (-not $Forcar) {
    $vaoAPublico = @($novidades, $paginaDownload, (Join-Path $raiz 'docs\portatil\LEIA-ME.txt'), (Join-Path $raiz 'docs\portatil\READ-ME.txt'), (Join-Path $raiz 'docs\portatil\LEEME.txt'))
    foreach ($arquivo in $vaoAPublico) {
        $achados = @(Select-String -LiteralPath $arquivo -Pattern 'TODO(dono)' -SimpleMatch -Encoding UTF8)
        if ($achados.Count -gt 0) {
            $linhas = ($achados | ForEach-Object { $_.LineNumber }) -join ', '
            throw "O arquivo $arquivo ainda tem recado interno 'TODO(dono)' (linha $linhas), e ele vai para o site ou para o pacote. Resolva o que o recado pede, apague o recado e rode de novo. $comoForcar"
        }
    }
}

$primeiroTitulo = Get-Content -LiteralPath $novidades -Encoding UTF8 | Where-Object { $_.StartsWith('## ') } | Select-Object -First 1
if (-not $primeiroTitulo -or -not ($primeiroTitulo -match ('^##\s+' + [regex]::Escape($versao) + '(\s|$)'))) {
    throw "Falta a entrada da versao $versao no topo de docs\site\novidades.md. Acrescente uma linha '## $versao - data' com o que mudou e rode de novo."
}

$nomeZip = "PS2-Kit-$versao-win-x64.zip"
$saida = Join-Path $raiz 'publish\site'
$zip = Join-Path $saida $nomeZip
$temp = Join-Path ([IO.Path]::GetTempPath()) ('ps2kit-empacotar-' + [guid]::NewGuid().ToString('N'))
$pasta = Join-Path $temp 'PS2 Kit'

try {
    New-Item -ItemType Directory -Force $temp | Out-Null
    & (Join-Path $PSScriptRoot 'publicar.ps1') -Destino $pasta -LimparSobras

    # A pasta "dados" e do usuario e nunca vai no pacote (o publicar.ps1 nao a cria; garante mesmo assim).
    $dados = Join-Path $pasta 'dados'
    if (Test-Path -LiteralPath $dados) { Remove-Item -LiteralPath $dados -Recurse -Force }

    New-Item -ItemType Directory -Force $saida | Out-Null
    # Entries are written one by one because, in Windows PowerShell 5.1, both Compress-Archive and
    # ZipFile.CreateFromDirectory write names with backslashes. Here every name is "PS2 Kit/sub/arquivo" (forward slashes).
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipTemp = "$zip.tmp"
    $somaTemp = "$zip.sha256.tmp"
    if (Test-Path -LiteralPath $zipTemp) { Remove-Item -LiteralPath $zipTemp -Force }
    if (Test-Path -LiteralPath $somaTemp) { Remove-Item -LiteralPath $somaTemp -Force }
    # Prefix to strip from entry names: resolved full path, so a short (8.3) temp path cannot mangle the names.
    $prefixo = (Get-Item -LiteralPath $pasta).FullName
    $raizNome = Split-Path $pasta -Leaf
    $arq = [System.IO.Compression.ZipFile]::Open($zipTemp, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        Get-ChildItem -LiteralPath $pasta -Recurse -File | ForEach-Object {
            $rel = $_.FullName.Substring($prefixo.Length).TrimStart('\').Replace('\', '/')
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($arq, $_.FullName, "$raizNome/$rel", [System.IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $arq.Dispose() }

    # The previous zip and .sha256 stay untouched until both new files exist; then both are replaced together.
    $soma = (Get-FileHash -LiteralPath $zipTemp -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($somaTemp, "$soma  $nomeZip`n", (New-Object System.Text.ASCIIEncoding))
    Move-Item -LiteralPath $zipTemp -Destination $zip -Force
    Move-Item -LiteralPath $somaTemp -Destination "$zip.sha256" -Force

    Copy-Item -LiteralPath $novidades -Destination $saida -Force
    Copy-Item -LiteralPath $paginaDownload -Destination $saida -Force
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}

Write-Output "Pronto: $saida"
Write-Output "  $nomeZip"
Write-Output "  $nomeZip.sha256  ($soma)"
Write-Output '  novidades.md'
Write-Output '  pagina-de-download.md'
Write-Output 'Antes de subir, siga docs\sobre-e-pacote.md (conferir o zip e a soma).'
