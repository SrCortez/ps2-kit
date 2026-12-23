# Monta a pasta solta do PS2 Kit (nao precisa instalar nada, nem o .NET).
# Uso: .\scripts\publicar.ps1                         -> publish\PS2 Kit
#      .\scripts\publicar.ps1 -Destino "X:\PS2 Kit"   -> cria ou atualiza essa pasta
#      -LimparSobras apaga a pasta temporaria da montagem ao final (o empacotar.ps1 usa).
# Atualizar NAO apaga nada da pasta de destino: so troca os arquivos do programa (a pasta "dados" fica).
# Texto sem acento de proposito: o PowerShell 5.1 le .ps1 sem BOM como ANSI.
param([string]$Destino, [switch]$LimparSobras)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot -Parent
if (-not $Destino) { $Destino = Join-Path $raiz 'publish\PS2 Kit' }

$exeFinal = Join-Path $Destino 'PS2 Kit.exe'
if (Get-Process | Where-Object { $_.Path -eq $exeFinal }) { throw 'O PS2 Kit dessa pasta esta aberto. Feche e rode de novo.' }

$temp = Join-Path ([IO.Path]::GetTempPath()) ('ps2kit-publicar-' + [guid]::NewGuid().ToString('N'))
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }

# Se algo falhar no meio, a pasta temporaria e apagada (finally); sem falha, so com -LimparSobras.
$montou = $false
try {
    & $dotnet publish (Join-Path $raiz 'src\PS2Kit.App') -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o $temp
    if ($LASTEXITCODE -ne 0) { throw 'O dotnet publish falhou.' }

    New-Item -ItemType Directory -Force $Destino | Out-Null
    Get-ChildItem $temp -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object {
        $nome = if ($_.Name -eq 'PS2Kit.App.exe') { 'PS2 Kit.exe' } else { $_.Name }
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $Destino $nome) -Force
    }
    # LICENCAS.txt: os avisos de licenca tem de acompanhar o programa (docs\licencas-de-terceiros.md).
    # A licenca do proprio PS2 Kit (GPL versao 3) tambem acompanha o programa, com nome que diz o que e.
    Copy-Item -LiteralPath (Join-Path $raiz 'LICENSE') -Destination (Join-Path $Destino 'LICENCA-GPL-3.0.txt') -Force
    foreach ($arquivo in 'LEIA-ME.txt', 'READ-ME.txt', 'LEEME.txt', 'LICENCAS.txt') {
        Copy-Item -LiteralPath (Join-Path $raiz "docs\portatil\$arquivo") -Destination $Destino -Force
    }
    $montou = $true
}
finally {
    if ((-not $montou -or $LimparSobras) -and (Test-Path -LiteralPath $temp)) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
Write-Output "Pronto: $Destino"
if (-not $LimparSobras) { Write-Output "Sobras da montagem em: $temp (pode apagar)" }
