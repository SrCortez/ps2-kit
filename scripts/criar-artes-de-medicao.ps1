# Desenha as capas da medicao no console (etapa 4, artes no padrao do OPL).
# Explicacao e roteiro: documento interno do projeto ("Como medir")
# e o modelo do resultado em docs/medicoes/modelo-artes-no-ps2.md.
#
# O que faz: cria, numa pasta NOVA do computador, as pastas A a F. Cada uma tem uma pasta ART com uma capa
# por codigo de jogo (<codigo>_COV.png; no grupo D, <codigo>_COV.jpg). A pessoa copia a pasta ART de um grupo
# para o pendrive, a mao. As imagens sao desenhadas aqui (numero grande sobre degrade): nenhuma arte de terceiro.
#
# REGRAS DE SEGURANCA (nao afrouxar):
#  - So grava numa pasta que ainda nao existe, numa unidade fixa do computador (nunca pendrive, cartao ou rede).
#  - Nao apaga nada.
# Arquivo so em ASCII: o PowerShell 5.1 le arquivo sem BOM como ANSI. Letras acentuadas das mensagens vem de [char].
#
# Uso:
#   powershell -File scripts\criar-artes-de-medicao.ps1 -Saida "$env:TEMP\artes-medicao" -Codigos SLUS_203.12,SLUS_209.46

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Saida,
    [Parameter(Mandatory = $true)][string[]]$Codigos
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$PSDefaultParameterValues = @{}

$a = [char]0x00E1   # a agudo
$ao = [char]0x00E3  # a til
$o = [char]0x00F3   # o agudo
$e = [char]0x00EA   # e circunflexo
$u = [char]0x00FA   # u agudo
$crase = [char]0x00E0   # a com crase

function Stop-Com([string]$Texto) {
    [Console]::Error.WriteLine($Texto)
    exit 1
}

# ---------------------------------------------------------------- conferencias antes de gravar

# O PowerShell 5.1 passa "-Codigos A,B" como um texto so quando chamado por -File.
$Codigos = @($Codigos | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
if ($Codigos.Count -eq 0) { Stop-Com "Informe ao menos um c${o}digo de jogo em -Codigos (por exemplo SLUS_203.12)." }
foreach ($c in $Codigos) {
    if ($c -cnotmatch '^[A-Z]{4}_\d{3}\.\d{2}$') {
        Stop-Com "O c${o}digo '$c' n${ao}o est${a} no formato do OPL (quatro letras, sublinhado, tr${e}s n${u}meros, ponto, dois n${u}meros: SLUS_203.12)."
    }
}

$cheio = [System.IO.Path]::GetFullPath($Saida)
if ((Test-Path -LiteralPath $cheio)) { Stop-Com "A pasta j${a} existe. Escolha outra." }
$raiz = [System.IO.Path]::GetPathRoot($cheio)
if (-not $raiz -or $raiz.StartsWith('\\')) { Stop-Com "Escolha uma pasta do computador (C:\..., D:\...), n${ao}o da rede." }
$tipo = (New-Object System.IO.DriveInfo($raiz)).DriveType
if ($tipo -ne [System.IO.DriveType]::Fixed) {
    Stop-Com "A pasta precisa ficar num disco do computador, n${ao}o em pendrive, cart${ao}o ou rede. Depois copie a pasta ART ${crase} m${ao}o para o pendrive."
}

Add-Type -AssemblyName PresentationCore, WindowsBase

# ---------------------------------------------------------------- desenho

# Duas cores por jogo, que mudam de um jogo para o outro, para a troca de capa ficar clara no video.
function Get-Cor([int]$Indice, [int]$Passo) {
    $h = (($Indice * 47 + $Passo * 160) % 360) / 60.0
    $x = [byte](255 * (1 - [Math]::Abs($h % 2 - 1)))
    switch ([int][Math]::Floor($h)) {
        0 { return [System.Windows.Media.Color]::FromRgb(255, $x, 0) }
        1 { return [System.Windows.Media.Color]::FromRgb($x, 255, 0) }
        2 { return [System.Windows.Media.Color]::FromRgb(0, 255, $x) }
        3 { return [System.Windows.Media.Color]::FromRgb(0, $x, 255) }
        4 { return [System.Windows.Media.Color]::FromRgb($x, 0, 255) }
        default { return [System.Windows.Media.Color]::FromRgb(255, 0, $x) }
    }
}

function New-Capa([int]$Numero, [int]$Largura, [int]$Altura) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $degrade = New-Object System.Windows.Media.LinearGradientBrush((Get-Cor $Numero 0), (Get-Cor $Numero 1), 90.0)
    $dc.DrawRectangle($degrade, $null, (New-Object System.Windows.Rect(0, 0, $Largura, $Altura)))
    $fonte = New-Object System.Windows.Media.Typeface('Arial Black')
    $texto = New-Object System.Windows.Media.FormattedText(
        [string]$Numero,
        [System.Globalization.CultureInfo]::InvariantCulture,
        [System.Windows.FlowDirection]::LeftToRight,
        $fonte,
        [double]($Altura * 0.45),
        [System.Windows.Media.Brushes]::White,
        1.0)
    $ponto = New-Object System.Windows.Point((($Largura - $texto.Width) / 2), (($Altura - $texto.Height) / 2))
    $dc.DrawText($texto, $ponto)
    $dc.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($Largura, $Altura, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $bitmap.Freeze()
    return $bitmap
}

function Save-Imagem($Imagem, [string]$Formato, [string]$Caminho) {
    switch ($Formato) {
        'Bgr24' {
            $quadro = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap($Imagem, [System.Windows.Media.PixelFormats]::Bgr24, $null, 0)
            $codificador = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
        }
        { $_ -in 'Indexed8', 'Indexed8Entrelacado' } {
            $paleta = New-Object System.Windows.Media.Imaging.BitmapPalette($Imagem, 256)
            $quadro = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap($Imagem, [System.Windows.Media.PixelFormats]::Indexed8, $paleta, 0)
            $codificador = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
            if ($Formato -eq 'Indexed8Entrelacado') { $codificador.Interlace = [System.Windows.Media.Imaging.PngInterlaceOption]::On }
            else { $codificador.Interlace = [System.Windows.Media.Imaging.PngInterlaceOption]::Off }
        }
        'Jpeg' {
            $quadro = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap($Imagem, [System.Windows.Media.PixelFormats]::Bgr24, $null, 0)
            $codificador = New-Object System.Windows.Media.Imaging.JpegBitmapEncoder
            $codificador.QualityLevel = 90
        }
    }
    $codificador.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($quadro))
    $arquivo = [System.IO.File]::Open($Caminho, [System.IO.FileMode]::CreateNew)
    try { $codificador.Save($arquivo) } finally { $arquivo.Dispose() }
}

# Grupo, largura, altura, formato, extensao. Tabela "Como medir" do desenho.
$grupos = @(
    @('A', 490, 700, 'Bgr24', '.png'),
    @('B', 140, 200, 'Indexed8', '.png'),
    @('C', 140, 200, 'Bgr24', '.png'),
    @('D', 140, 200, 'Jpeg', '.jpg'),
    @('E', 1000, 1400, 'Bgr24', '.png'),
    @('F', 140, 200, 'Indexed8Entrelacado', '.png')
)

[void](New-Item -ItemType Directory -Path $cheio)
foreach ($g in $grupos) {
    $pastaArt = Join-Path (Join-Path $cheio $g[0]) 'ART'
    [void](New-Item -ItemType Directory -Path $pastaArt -Force)
    for ($i = 0; $i -lt $Codigos.Count; $i++) {
        $imagem = New-Capa ($i + 1) $g[1] $g[2]
        Save-Imagem $imagem $g[3] (Join-Path $pastaArt ($Codigos[$i] + '_COV' + $g[4]))
    }
}

Write-Output ("Pronto: grupos A a F em " + $cheio + " (" + $Codigos.Count + " capas em cada).")
Write-Output ("Copie a pasta ART de um grupo para a raiz do pendrive, ${crase} m${ao}o, e siga o roteiro do desenho.")
