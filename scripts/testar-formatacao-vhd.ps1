# Roda os testes de formatacao dentro de VHDs criados pelos proprios testes (VhdFormatTests).
# Rodar num PowerShell de administrador. Explicacao: docs/formatacao.md
#
# Este script NAO mexe em disco nenhum: so confere o ambiente, liga a variavel PS2KIT_TESTE_VHD e chama dotnet test.
# Arquivo so em ASCII: o PowerShell 5.1 le arquivo sem BOM como ANSI.

[CmdletBinding()]
param(
    # Arquivo .md do resultado. Padrao: docs/medicoes/2026-12-formatacao-vhd-testes.md no repositorio.
    [string]$Saida = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$identidade = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identidade)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Este script precisa de um PowerShell de administrador. Nada foi alterado.' -ForegroundColor Yellow
    Write-Host 'Menu Iniciar, digite PowerShell, botao direito, "Executar como administrador", e rode o comando de novo.'
    exit 1
}

$raiz = Split-Path -Parent $PSScriptRoot
$projeto = Join-Path $raiz 'tests\PS2Kit.Core.Tests\PS2Kit.Core.Tests.csproj'
if (-not [IO.File]::Exists($projeto)) { throw "Nao achei $projeto. Nada foi alterado." }

$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (-not [IO.File]::Exists($dotnet)) { throw 'Nao achei o dotnet. Instale o SDK do .NET 10. Nada foi alterado.' }

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$livre = (New-Object IO.DriveInfo($temp.Substring(0, 1))).AvailableFreeSpace
if ($livre -lt 5368709120) {
    throw "Ha so $([math]::Round($livre / 1GB, 1)) GB livres na unidade da pasta temporaria; preciso de 5 GB. Nada foi alterado."
}

# Resultado: nunca sobrescreve arquivo existente.
if (-not $Saida) { $Saida = Join-Path $raiz 'docs\medicoes\2026-12-formatacao-vhd-testes.md' }
$Saida = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Saida)
if ([IO.Path]::GetExtension($Saida) -ne '.md') { throw 'O arquivo de -Saida precisa terminar em .md. Nada foi alterado.' }
$null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Saida))
if ([IO.File]::Exists($Saida)) {
    $novoNome = [IO.Path]::GetFileNameWithoutExtension($Saida) + (Get-Date -Format '-yyyyMMdd-HHmmss') + '.md'
    $Saida = Join-Path ([IO.Path]::GetDirectoryName($Saida)) $novoNome
}

# Quantos testes de VHD existem, contados no codigo: o resultado so e OK se todos passarem.
$fonte = Join-Path $raiz 'tests\PS2Kit.Core.Tests\Formatting\VhdFormatTests.cs'
$esperados = [regex]::Matches([IO.File]::ReadAllText($fonte), '(?m)^\s*\[VhdFact\]').Count
if ($esperados -lt 1) { throw "Nao achei nenhum teste de VHD em $fonte. Nada foi alterado." }

Write-Host 'ANTES DE COMECAR' -ForegroundColor Yellow
Write-Host '1. Ejete e tire os pendrives, cartoes e HDs externos USB.'
Write-Host '2. Se o Windows perguntar se deseja formatar um disco, clique em CANCELAR.'
Write-Host '3. Espere terminar, sem fechar a janela.'
Write-Host '4. NAO aperte Ctrl+C nem copie texto desta janela: isso interrompe ou congela o teste.' -ForegroundColor Yellow
Write-Host '   O resultado fica num arquivo, nao precisa copiar nada.'
Write-Host '5. Deixe ABERTOS os programas que voce usa no dia a dia (monitor de temperatura, antivirus): e parte do teste.'
Write-Host 'Duracao esperada: de 10 a 20 minutos (estimativa). Algumas partes ficam minutos sem texto novo.'
$null = Read-Host 'Pronto? Aperte Enter para comecar (ou Ctrl+C para desistir)'

# Tira numeros de serie (do volume, no chkdsk, e o final da serie do disco, no log) e o nome do usuario.
function Format-Publico([string]$Texto) {
    if ($env:USERPROFILE) { $Texto = $Texto.Replace($env:USERPROFILE, '%USERPROFILE%') }
    if ($env:USERNAME) { $Texto = [regex]::Replace($Texto, '(?i)(?<!\w)' + [regex]::Escape($env:USERNAME) + '(?!\w)', '(usuario)') }
    $Texto = [regex]::Replace($Texto, '(?<![0-9A-Fa-f-])[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}(?![0-9A-Fa-f-])', '(serie removida)')
    return [regex]::Replace($Texto, '\*{4}\S+', '****')
}

# Le o .trx do dotnet test. O contador de ignorados do proprio arquivo nao e confiavel: conta teste por teste.
function Read-Trx([string]$Caminho) {
    $xml = New-Object System.Xml.XmlDocument
    $xml.XmlResolver = $null
    $xml.Load($Caminho)
    foreach ($r in $xml.SelectNodes("//*[local-name()='UnitTestResult']")) {
        $saidaTeste = $r.SelectSingleNode("*[local-name()='Output']/*[local-name()='StdOut']")
        $erro = $r.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']/*[local-name()='Message']")
        New-Object PSObject -Property @{
            Nome    = $r.GetAttribute('testName')
            Estado  = $r.GetAttribute('outcome')
            Duracao = $r.GetAttribute('duration')
            Saida   = $(if ($saidaTeste) { $saidaTeste.InnerText } else { '' })
            Erro    = $(if ($erro) { $erro.InnerText } else { '' })
        }
    }
}

$pastaTrx = Join-Path $temp ('ps2kit-resultado-' + [Guid]::NewGuid().ToString('N'))
$variaveis = @{ PS2KIT_TESTE_VHD = '1'; MSBUILDDISABLENODEREUSE = '1' }
$anteriores = @{}
foreach ($nome in $variaveis.Keys) { $anteriores[$nome] = [Environment]::GetEnvironmentVariable($nome, 'Process') }

$trx = Join-Path $pastaTrx 'vhd.trx'
$linhas = New-Object System.Collections.ArrayList
$codigo = -1
$certo = $false
$codificacao = [Console]::OutputEncoding
try {
    foreach ($nome in $variaveis.Keys) { [Environment]::SetEnvironmentVariable($nome, $variaveis[$nome], 'Process') }
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
    # No 5.1, texto no stderr de programa nativo viraria erro fatal com 'Stop'.
    $ErrorActionPreference = 'Continue'
    # Se a janela for fechada no meio, fica pelo menos a saida ate ali; no fim o arquivo e trocado pelo resultado inteiro.
    $semBom = New-Object Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($Saida, "# Testes de formatacao em VHD`r`n`r`nINTERROMPIDO ou ainda rodando. Saida do dotnet test ate aqui:`r`n`r`n", $semBom)
    # Sem processos do compilador sobrando como administrador depois do fim.
    & $dotnet test $projeto -c Release '-p:UseSharedCompilation=false' --filter 'FullyQualifiedName~VhdFormatTests' --results-directory $pastaTrx --logger 'trx;LogFileName=vhd.trx' --logger 'console;verbosity=normal' 2>&1 | ForEach-Object {
        $texto = "$_"
        Write-Host $texto
        [void]$linhas.Add($texto)
        try { [IO.File]::AppendAllText($Saida, (Format-Publico "    $texto") + "`r`n", $semBom) } catch { } # so a copia parcial
    }
    $codigo = $LASTEXITCODE
}
finally {
    $ErrorActionPreference = 'Stop'
    # Valor nulo apaga a variavel.
    foreach ($nome in $variaveis.Keys) { [Environment]::SetEnvironmentVariable($nome, $anteriores[$nome], 'Process') }
    [Console]::OutputEncoding = $codificacao

    $testes = @()
    $erroTrx = ''
    try {
        if ([IO.File]::Exists($trx)) { $testes = @(Read-Trx $trx) }
        else { $erroTrx = 'O dotnet test nao gerou o arquivo de resultado.' }
    }
    catch { $erroTrx = "Nao consegui ler o arquivo de resultado: $($_.Exception.Message)" }
    $passaram = @($testes | Where-Object { $_.Estado -eq 'Passed' }).Count
    $ignorados = @($testes | Where-Object { $_.Estado -eq 'NotExecuted' }).Count
    $falharam = $testes.Count - $passaram - $ignorados
    $certo = ($codigo -eq 0) -and ($passaram -eq $esperados) -and ($testes.Count -eq $esperados)
    $resumo = $(if ($certo) { 'OK: todos os testes de VHD passaram' } else { 'FALHOU ou incompleto' })
    $contagem = "Esperados: $esperados. Passaram: $passaram. Falharam: $falharam. Ignorados: $ignorados."

    $md = New-Object System.Collections.ArrayList
    $windows = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    [void]$md.Add('# Testes de formatacao em VHD')
    [void]$md.Add('')
    [void]$md.Add("- Data: $(Get-Date -Format 'yyyy-MM-dd HH:mm')")
    [void]$md.Add("- Windows: build $($windows.CurrentBuildNumber).$($windows.UBR)")
    [void]$md.Add("- Resultado: $resumo")
    [void]$md.Add("- $contagem Codigo de saida: $codigo")
    if ($erroTrx) { [void]$md.Add("- Aviso: $erroTrx") }
    [void]$md.Add('')
    [void]$md.Add('| Teste | Estado | Duracao |')
    [void]$md.Add('|---|---|---|')
    foreach ($t in $testes) { [void]$md.Add("| $($t.Nome) | $($t.Estado) | $($t.Duracao) |") }
    # Aparece tambem quando o teste passa: recusa segura e tolerada, mas tem de ser vista.
    $recusas = @(foreach ($t in $testes) {
        foreach ($m in [regex]::Matches($t.Saida, '(?m)^RECUSAS NA TRAVA INICIAL:[^\r\n]*')) { "- $($t.Nome.Split('.')[-1]): $($m.Value)" }
    })
    [void]$md.Add('')
    if ($recusas.Count -eq 0) { $recusas = @('- RECUSAS NA TRAVA INICIAL: nenhuma contagem na saida dos testes.') }
    foreach ($r in $recusas) { [void]$md.Add($r) }
    foreach ($t in $testes) {
        [void]$md.Add('')
        [void]$md.Add("## $($t.Nome): $($t.Estado)")
        [void]$md.Add('')
        [void]$md.Add('~~~text')
        if ($t.Erro) { [void]$md.Add("ERRO: $($t.Erro)") }
        # Aqui estao o log da formatacao, o que o Windows leu de volta e o chkdsk.
        [void]$md.Add($t.Saida)
        [void]$md.Add('~~~')
    }
    if (-not $certo) {
        [void]$md.Add('')
        [void]$md.Add('## Saida do dotnet test')
        [void]$md.Add('')
        [void]$md.Add('~~~text')
        foreach ($linha in $linhas) { [void]$md.Add($linha) }
        [void]$md.Add('~~~')
    }
    $publico = Format-Publico ([string]::Join("`r`n", [string[]]$md.ToArray([string])))
    [IO.File]::WriteAllText($Saida, $publico + "`r`n", (New-Object Text.UTF8Encoding($false)))

    # So o arquivo e a pasta que este script criou, sem apagar em cascata.
    try {
        if ([IO.File]::Exists($trx)) { [IO.File]::Delete($trx) }
        if ([IO.Directory]::Exists($pastaTrx)) { [IO.Directory]::Delete($pastaTrx, $false) }
    }
    catch { Write-Host "Sobrou a pasta $pastaTrx ($($_.Exception.Message)). Pode apagar." }

    Write-Host ''
    Write-Host "Resultado: $resumo"
    Write-Host $contagem
    foreach ($r in $recusas) { Write-Host (Format-Publico $r) }
    Write-Host "Gravado em: $Saida"
    Write-Host 'Se uma execucao foi interrompida, pode sobrar pasta ps2kit-resultado-* em %TEMP%. Para apagar: Remove-Item "$env:TEMP\ps2kit-resultado-*" -Recurse'
}
if ($certo) { exit 0 }
if ($codigo -gt 0) { exit $codigo }
exit 1
