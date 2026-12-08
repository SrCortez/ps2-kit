# Mede o comportamento da formatacao do Windows DENTRO DE UM VHD criado por este script.
# Rodar num PowerShell de administrador. Explicacao: docs/formatacao.md
#
# REGRAS DE SEGURANCA (nao afrouxar):
#  - O numero do disco vem SO de Get-DiskImage para o arquivo VHD criado aqui.
#  - Toda chamada que apaga ou grava chama Assert-MeuVhd imediatamente antes e usa o numero devolvido.
#  - Nunca usar letra de unidade, curinga ou pipeline de Get-Disk como alvo.
#  - Falha em Assert-MeuVhd interrompe tudo: nao vira "medicao com erro".
# Arquivo so em ASCII: o PowerShell 5.1 le arquivo sem BOM como ANSI.

[CmdletBinding()]
param(
    # Arquivo .md do resultado. Padrao: docs/medicoes/2026-12-formatacao-vhd-resultado.md no repositorio.
    [string]$Saida = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# Os comandos do modulo Storage NAO herdam a preferencia acima: cada um leva -ErrorAction Stop.
$ProgressPreference = 'SilentlyContinue'
# Ignora parametros padrao do perfil do usuario, que poderiam mudar o alvo de um comando.
$PSDefaultParameterValues = @{}

$TamanhoVhd      = [uint64]68719476736   # 64 GB (65536 MB)
$TamanhoVhdMb    = 65536
$InicioParticao  = [uint64]1048576       # 1 MB
$Cluster         = [uint32]32768         # 32 KB
$EspacoLivreMin  = [int64]5368709120     # 5 GB
$BusTypeVhd      = 15                    # File Backed Virtual

$script:Linhas         = New-Object System.Collections.ArrayList
$script:CaminhoVhd     = $null
$script:Guid           = $null
$script:NumeroAnexado  = $null
$script:PararTudo      = $false

# ---------------------------------------------------------------- texto e registro

function Format-Texto([string]$Texto) {
    if ($env:USERPROFILE) { $Texto = $Texto.Replace($env:USERPROFILE, '%USERPROFILE%') }
    return (($Texto -replace '\s+', ' ') -replace '\|', '/').Trim()
}

function Add-Linha([string]$Medicao, [string]$Resultado, [string]$Tempo, [string]$Detalhe) {
    $linha = '| {0} | {1} | {2} | {3} |' -f (Format-Texto $Medicao), (Format-Texto $Resultado), $Tempo, (Format-Texto $Detalhe)
    [void]$script:Linhas.Add($linha)
    Write-Host $linha
}

function Get-Segundos($Relogio) {
    return $Relogio.Elapsed.TotalSeconds.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) + ' s'
}

# ---------------------------------------------------------------- trava de seguranca

function Stop-PorSeguranca([string]$Motivo) {
    $script:PararTudo = $true
    throw "PARADA DE SEGURANCA: $Motivo Nenhum outro comando de disco sera executado."
}

# Unica origem do numero de disco usado em comandos que apagam ou gravam. So le; nunca altera nada.
function Assert-MeuVhd {
    try {
        if ($script:PararTudo) { throw 'uma parada de seguranca anterior ja aconteceu.' }
        if (-not $script:CaminhoVhd) { throw 'o VHD ainda nao foi criado.' }
        if ($null -eq $script:NumeroAnexado) { throw 'o numero do disco nao foi registrado ao anexar.' }

        $imagens = @(Get-DiskImage -ImagePath $script:CaminhoVhd -ErrorAction Stop)
        if ($imagens.Count -ne 1 -or $null -eq $imagens[0]) { throw 'a imagem nao foi encontrada.' }
        $imagem = $imagens[0]
        if ($imagem.ImagePath -ne $script:CaminhoVhd) { throw 'o Windows devolveu outra imagem.' }
        if (-not ($imagem.Attached -is [bool]) -or -not $imagem.Attached) { throw 'a imagem nao esta anexada.' }
        # Conferir nulo ANTES de converter: [uint32]$null vira 0, que e um disco de verdade.
        if ($null -eq $imagem.Number) { throw 'a imagem esta sem numero de disco.' }
        $numero = [uint32]$imagem.Number
        if ($numero -ne $script:NumeroAnexado) { throw "o numero mudou de $($script:NumeroAnexado) para $numero." }

        $discos = @(Get-Disk -Number $numero -ErrorAction Stop)
        if ($discos.Count -ne 1 -or $null -eq $discos[0]) { throw "o disco $numero nao foi encontrado." }
        $disco = $discos[0]
        if ($null -eq $disco.Number -or [uint32]$disco.Number -ne $numero) { throw 'o disco devolvido tem outro numero.' }
        # Valor numerico cru: o texto mostrado por Get-Disk vem do arquivo de formatacao do modulo.
        $bus = $disco.CimInstanceProperties['BusType'].Value
        if ($null -eq $bus -or [int]$bus -ne $BusTypeVhd) { throw "o disco $numero tem BusType '$bus', e nao 15 (File Backed Virtual)." }
        if ($null -eq $disco.Size -or [uint64]$disco.Size -ne $TamanhoVhd) { throw "o disco $numero tem $($disco.Size) bytes, e nao $TamanhoVhd." }
        if (-not ($disco.IsSystem -is [bool]) -or $disco.IsSystem) { throw "o disco $numero e de sistema, ou isso nao pode ser lido." }
        if (-not ($disco.IsBoot -is [bool]) -or $disco.IsBoot) { throw "o disco $numero e de boot, ou isso nao pode ser lido." }
        # Para VHD o Windows costuma informar o caminho do arquivo em Location. Se informar outro, para.
        if ($disco.Location -and $disco.Location -match '\.vhdx?$' -and $disco.Location -notlike "*$($script:Guid)*") {
            throw "o disco $numero pertence a outro arquivo VHD."
        }
    }
    catch {
        Stop-PorSeguranca $_.Exception.Message
    }
    return $numero
}

# Devolve a unica particao do VHD, ja conferida.
function Get-MinhaParticao {
    $n = Assert-MeuVhd
    $particoes = @(Get-Partition -DiskNumber $n -ErrorAction Stop)
    if ($particoes.Count -ne 1 -or $null -eq $particoes[0]) { throw "esperava 1 particao no VHD e achei $($particoes.Count)." }
    $p = $particoes[0]
    if ($null -eq $p.DiskNumber -or [uint32]$p.DiskNumber -ne $n) { Stop-PorSeguranca 'a particao devolvida e de outro disco.' }
    return $p
}

# ---------------------------------------------------------------- operacoes no VHD

# Limpa (se preciso), inicializa em MBR e cria 1 particao. TamanhoParticao 0 = disco inteiro.
function Reset-MeuVhd([string]$Nome, [string]$TipoMbr, [uint64]$TamanhoParticao) {
    $n = Assert-MeuVhd
    $estilo = [string](Get-Disk -Number $n -ErrorAction Stop).PartitionStyle
    if ($estilo -ne 'RAW') {
        $n = Assert-MeuVhd
        $relogio = [Diagnostics.Stopwatch]::StartNew()
        Clear-Disk -Number $n -RemoveData -Confirm:$false -ErrorAction Stop
        $relogio.Stop()
        $estilo = [string](Get-Disk -Number $n -ErrorAction Stop).PartitionStyle
        Add-Linha "$Nome - Clear-Disk" 'ok' (Get-Segundos $relogio) "Estilo depois do Clear: $estilo"
    }

    if ($estilo -eq 'RAW') {
        $n = Assert-MeuVhd
        $relogio = [Diagnostics.Stopwatch]::StartNew()
        Initialize-Disk -Number $n -PartitionStyle MBR -ErrorAction Stop
        $relogio.Stop()
        Add-Linha "$Nome - Initialize-Disk MBR" 'ok' (Get-Segundos $relogio) ''
    }
    else {
        Add-Linha "$Nome - Initialize-Disk MBR" 'pulado' '-' "O disco nao ficou RAW depois do Clear ($estilo)"
    }

    # Sem -IsActive (nao ativa) e sem letra de unidade.
    $n = Assert-MeuVhd
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    if ($TamanhoParticao -eq 0) {
        $null = New-Partition -DiskNumber $n -Offset $InicioParticao -UseMaximumSize -MbrType $TipoMbr -ErrorAction Stop
    }
    else {
        $null = New-Partition -DiskNumber $n -Offset $InicioParticao -Size $TamanhoParticao -MbrType $TipoMbr -ErrorAction Stop
    }
    $relogio.Stop()
    $p = Get-MinhaParticao
    Add-Linha "$Nome - New-Partition" 'ok' (Get-Segundos $relogio) "MbrType=$($p.MbrType) Offset=$($p.Offset) IsActive=$($p.IsActive) Size=$($p.Size)"
}

function Format-MeuVhd([string]$Nome, [string]$Sistema) {
    $p = Get-MinhaParticao
    $n = Assert-MeuVhd
    $relogio = [Diagnostics.Stopwatch]::StartNew()
    if ($null -eq $p -or [uint32]$p.DiskNumber -ne $n) { Stop-PorSeguranca 'a particao a formatar nao e do VHD.' }
    $null = Format-Volume -Partition $p -FileSystem $Sistema -AllocationUnitSize $Cluster -NewFileSystemLabel 'MEDICAO' -Confirm:$false -ErrorAction Stop
    $relogio.Stop()
    $p = Get-MinhaParticao
    $v = Get-Volume -Partition $p -ErrorAction Stop
    Add-Linha "$Nome - Format-Volume" 'ok' (Get-Segundos $relogio) "FileSystem=$($v.FileSystem) AllocationUnitSize=$($v.AllocationUnitSize) MbrType=$($p.MbrType) Offset=$($p.Offset) IsActive=$($p.IsActive) Size=$($v.Size)"
}

# Isola a medicao: erro comum vira linha na tabela; parada de seguranca interrompe tudo.
function Invoke-Medicao([string]$Nome, [scriptblock]$Bloco) {
    Write-Host ''
    Write-Host "== $Nome"
    try {
        $null = & $Bloco
    }
    catch {
        Add-Linha $Nome 'ERRO' '-' "$($_.Exception.Message) [$($_.FullyQualifiedErrorId)]"
        if ($script:PararTudo) { throw }
    }
}

# Abre um arquivo do VHD sem compartilhar (pelo caminho \\?\Volume{...}, sem letra) e tenta o Clear-Disk.
function Test-ClearComArquivoAberto([string]$Nome) {
    $p = Get-MinhaParticao
    $volumes = @(Get-Volume -Partition $p -ErrorAction Stop)
    if ($volumes.Count -ne 1 -or $null -eq $volumes[0]) { throw 'nao achei o volume do VHD.' }
    $raiz = [string]$volumes[0].Path
    if ($raiz -notmatch '^\\\\\?\\Volume\{[0-9A-Fa-f-]+\}\\$') { throw "caminho de volume inesperado: $raiz" }

    $alca = $null
    $fluxo = $null
    try {
        $null = Assert-MeuVhd
        $alca = [Ps2KitMedicao.Arquivo]::CriarExclusivo($raiz + 'aberto.bin')
        $fluxo = New-Object System.IO.FileStream($alca, [IO.FileAccess]::ReadWrite, 4096)
        $dados = New-Object byte[] 65536
        $fluxo.Write($dados, 0, $dados.Length)
        $fluxo.Flush($true)

        $limpou = $false
        $mensagem = 'sem erro'
        $n = Assert-MeuVhd
        $relogio = [Diagnostics.Stopwatch]::StartNew()
        try {
            Clear-Disk -Number $n -RemoveData -Confirm:$false -ErrorAction Stop
            $limpou = $true
        }
        catch {
            $mensagem = "$($_.Exception.Message) [$($_.FullyQualifiedErrorId)]"
        }
        $relogio.Stop()

        $escrita = 'a alca ainda grava'
        try {
            $fluxo.Write($dados, 0, $dados.Length)
            $fluxo.Flush($true)
        }
        catch {
            $escrita = "a alca parou de gravar: $($_.Exception.Message)"
        }

        $n = Assert-MeuVhd
        $estilo = [string](Get-Disk -Number $n -ErrorAction Stop).PartitionStyle
        $restantes = @(Get-Partition -DiskNumber $n -ErrorAction SilentlyContinue).Count
        $resposta = 'NAO: o Clear-Disk foi recusado'
        if ($limpou) { $resposta = 'SIM: o Clear-Disk passou por cima do arquivo aberto' }
        Add-Linha "$Nome - Clear-Disk derruba volume em uso?" $resposta (Get-Segundos $relogio) "Mensagem: $mensagem. Depois: estilo=$estilo, particoes=$restantes, $escrita"
    }
    finally {
        if ($null -ne $fluxo) { try { $fluxo.Dispose() } catch { Write-Host "Aviso ao fechar o arquivo: $($_.Exception.Message)" } }
        if ($null -ne $alca) { try { $alca.Dispose() } catch { Write-Host "Aviso ao fechar a alca: $($_.Exception.Message)" } }
    }
}

# ---------------------------------------------------------------- limpeza

# Desanexa so o VHD deste script e apaga so os dois arquivos e a pasta que ele criou (sem apagar em cascata).
function Remove-MeuVhd([string]$Pasta, [string]$Temp) {
    try {
        $resolvida = [IO.Path]::GetFullPath($Pasta)
        if (-not $resolvida.StartsWith($Temp, [StringComparison]::OrdinalIgnoreCase)) { throw 'a pasta nao esta dentro da pasta temporaria.' }
        if (-not $script:Guid -or $resolvida -notlike "*$($script:Guid)*") { throw 'a pasta nao contem o identificador deste script.' }
        if (-not [IO.Directory]::Exists($resolvida)) { return 'nada a remover' }
        if (([IO.File]::GetAttributes($resolvida) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'a pasta virou um atalho para outro lugar.' }

        $vhd = Join-Path $resolvida 'medicao.vhd'
        if ([IO.File]::Exists($vhd)) {
            $imagem = $null
            try { $imagem = Get-DiskImage -ImagePath $vhd -ErrorAction Stop } catch { Write-Host "Aviso: nao consegui ler o VHD ($($_.Exception.Message))" }
            if ($null -ne $imagem -and $imagem.Attached) {
                $null = Dismount-DiskImage -ImagePath $vhd -ErrorAction Stop
                if ((Get-DiskImage -ImagePath $vhd -ErrorAction Stop).Attached) { throw 'o VHD continua anexado.' }
            }
            # O Windows pode segurar o arquivo por instantes depois de desanexar.
            for ($i = 1; [IO.File]::Exists($vhd); $i++) {
                try { [IO.File]::Delete($vhd) }
                catch {
                    if ($i -ge 10) { throw }
                    Start-Sleep -Milliseconds 500
                }
            }
        }
        [IO.File]::Delete((Join-Path $resolvida 'criar-vhd.txt'))
        [IO.Directory]::Delete($resolvida, $false)
        return 'VHD desanexado e pasta temporaria removida'
    }
    catch {
        $aviso = "SOBROU: $Pasta. Motivo: $($_.Exception.Message) Para resolver: reinicie o PC (isso desanexa o VHD) e apague essa pasta."
        Write-Warning $aviso
        return $aviso
    }
}

# ================================================================ inicio

$identidade = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identidade)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Este script precisa de um PowerShell de administrador. Nada foi alterado.' -ForegroundColor Yellow
    Write-Host 'Menu Iniciar, digite PowerShell, botao direito, "Executar como administrador", e rode o comando de novo.'
    exit 1
}

# Resultado: nunca sobrescreve arquivo existente.
if (-not $Saida) { $Saida = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\medicoes\2026-12-formatacao-vhd-resultado.md' }
$Saida = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Saida)
if ([IO.Path]::GetExtension($Saida) -ne '.md') { throw 'O arquivo de -Saida precisa terminar em .md. Nada foi alterado.' }
$null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Saida))
if ([IO.File]::Exists($Saida)) {
    $novoNome = [IO.Path]::GetFileNameWithoutExtension($Saida) + (Get-Date -Format '-yyyyMMdd-HHmmss') + '.md'
    $Saida = Join-Path ([IO.Path]::GetDirectoryName($Saida)) $novoNome
}

# Pasta temporaria. So caracteres simples: o caminho vai dentro do roteiro do diskpart.
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
if ($temp -notmatch '^[A-Za-z]:\\[A-Za-z0-9 _.\\~()-]+$') {
    throw "A pasta temporaria ($temp) tem acento ou simbolo no caminho. Defina TEMP e TMP para uma pasta simples, como C:\Temp. Nada foi alterado."
}
$livre = (New-Object IO.DriveInfo($temp.Substring(0, 1))).AvailableFreeSpace
if ($livre -lt $EspacoLivreMin) {
    throw "Ha so $([math]::Round($livre / 1GB, 1)) GB livres na unidade da pasta temporaria; preciso de 5 GB. Nada foi alterado."
}

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace Ps2KitMedicao
{
    public static class Arquivo
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        // Leitura e escrita, sem compartilhar, CREATE_NEW (nunca abre algo que ja existe).
        public static SafeFileHandle CriarExclusivo(string caminho)
        {
            SafeFileHandle h = CreateFile(caminho, 0xC0000000u, 0u, IntPtr.Zero, 1u, 0x80u, IntPtr.Zero);
            if (h.IsInvalid) { throw new Win32Exception(Marshal.GetLastWin32Error()); }
            return h;
        }
    }
}
'@

$script:Guid = [Guid]::NewGuid().ToString('N')
$pasta = Join-Path $temp "ps2kit-medicao-$($script:Guid)"
$limpeza = 'nao executada'
$falhaGeral = $null
$concluido = $false

try {
    if ([IO.Directory]::Exists($pasta)) { throw 'a pasta temporaria ja existe.' }
    $null = [IO.Directory]::CreateDirectory($pasta)
    $vhdNovo = Join-Path $pasta 'medicao.vhd'
    $roteiro = Join-Path $pasta 'criar-vhd.txt'

    # O diskpart recebe UM comando, que so cria um arquivo. Nao ha "select", "clean" nem "format".
    [IO.File]::WriteAllText($roteiro, "create vdisk file=`"$vhdNovo`" maximum=$TamanhoVhdMb type=expandable`r`n", [Text.Encoding]::ASCII)
    $diskpart = Join-Path ([Environment]::SystemDirectory) 'diskpart.exe'
    Write-Host "Criando VHD dinamico de 64 GB em $vhdNovo"
    $saidaDiskpart = (& $diskpart /s $roteiro | Out-String)
    if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($vhdNovo)) { throw "o diskpart nao criou o VHD (codigo $LASTEXITCODE): $saidaDiskpart" }
    $script:CaminhoVhd = $vhdNovo

    $numerosAntes = @(Get-Disk -ErrorAction Stop | ForEach-Object { [string]$_.Number })
    $null = Mount-DiskImage -ImagePath $script:CaminhoVhd -StorageType VHD -Access ReadWrite -NoDriveLetter -ErrorAction Stop
    for ($i = 0; $i -lt 40; $i++) {
        $imagem = Get-DiskImage -ImagePath $script:CaminhoVhd -ErrorAction Stop
        if ($imagem.Attached -and $null -ne $imagem.Number) {
            if (@(Get-Disk -ErrorAction Stop | Where-Object { $_.Number -eq $imagem.Number }).Count -eq 1) { break }
        }
        Start-Sleep -Milliseconds 250
    }
    if (-not $imagem.Attached -or $null -eq $imagem.Number) { throw 'o VHD foi criado, mas o Windows nao informou o numero do disco.' }
    if ($numerosAntes -contains [string]$imagem.Number) { Stop-PorSeguranca "o disco $($imagem.Number) ja existia antes de anexar o VHD." }
    $script:NumeroAnexado = [uint32]$imagem.Number
    $n = Assert-MeuVhd
    Write-Host "VHD anexado e conferido: disco $n. So ele sera alterado."

    Invoke-Medicao 'A. exFAT 32 KB, 64 GB' {
        Reset-MeuVhd 'A. exFAT 64 GB' 'IFS' 0
        Format-MeuVhd 'A. exFAT 64 GB' 'exFAT'
    }
    Invoke-Medicao 'B. FAT32 32 KB, 8 GB' {
        Reset-MeuVhd 'B. FAT32 8 GB' 'FAT32' ([uint64]8589934592)
        Format-MeuVhd 'B. FAT32 8 GB' 'FAT32'
    }
    Invoke-Medicao 'C. FAT32 32 KB, 64 GB' {
        Reset-MeuVhd 'C. FAT32 64 GB' 'FAT32' 0
        Format-MeuVhd 'C. FAT32 64 GB' 'FAT32'
    }
    Invoke-Medicao 'D. Clear-Disk com arquivo aberto' {
        Reset-MeuVhd 'D. Volume em uso' 'IFS' 0
        Format-MeuVhd 'D. Volume em uso' 'exFAT'
        Test-ClearComArquivoAberto 'D. Volume em uso'
    }
    $concluido = $true
}
catch {
    $falhaGeral = $_.Exception.Message
    Write-Warning $falhaGeral
}
finally {
    $limpeza = Remove-MeuVhd $pasta $temp

    $windows = 'nao lido'
    try {
        $cv = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
        $windows = "$($cv.DisplayVersion), build $($cv.CurrentBuildNumber).$($cv.UBR)"
    }
    catch { Write-Host "Aviso: nao li a versao do Windows ($($_.Exception.Message))" }

    $situacao = 'INTERROMPIDA pelo usuario'
    if ($concluido) { $situacao = 'completa (veja linhas com ERRO na tabela, se houver)' }
    if ($falhaGeral) { $situacao = 'INTERROMPIDA: ' + (Format-Texto $falhaGeral) }
    $texto = @(
        '# Resultado da medicao de formatacao em VHD'
        ''
        "- Data: $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
        "- Windows: $windows"
        "- PowerShell: $($PSVersionTable.PSVersion)"
        "- Execucao: $situacao"
        "- Limpeza: $(Format-Texto $limpeza)"
        ''
        '| Medicao | Resultado | Tempo | Detalhe |'
        '|---|---|---|---|'
    ) + @($script:Linhas)
    Write-Host ''
    $texto | ForEach-Object { Write-Host $_ }
    try {
        [IO.File]::WriteAllText($Saida, (($texto -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
        Write-Host ''
        Write-Host "Resultado gravado em: $Saida"
    }
    catch {
        Write-Warning "Nao consegui gravar $Saida ($($_.Exception.Message)). Copie a tabela acima da tela."
    }
}

if ($falhaGeral) { exit 1 }
