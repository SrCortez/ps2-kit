# Compila a FatFs original (pasta fonte) e gera as fixtures dos testes. Explicacao: LEIA-ME.txt
# Uso: .\tools\fatfs-referencia\gerar-fixtures.ps1 [-Destino <pasta>]
# So trabalha com ARQUIVOS numa pasta temporaria. Nunca abre disco nem volume, nao pede administrador.
# Texto sem acento de proposito: o PowerShell 5.1 le .ps1 sem BOM como ANSI.
param([string]$Destino = (Join-Path $PSScriptRoot '..\..\tests\PS2Kit.Core.Tests\Formatting\Fixtures'))
$ErrorActionPreference = 'Stop'

# 1. A fonte tem que ser exatamente a que foi baixada do commit fixado.
$hashes = @{
    'ff.c'        = 'ebe1f68592b3f51a9ee92dba97b5a0512fa61c48989b169fbe19e6071ffd6646'
    'ff.h'        = '42920ae4d6080bfc2a72d92a9969b5e94eeaff070e5e71d90da9ab6d7d8e158e'
    'ffconf.h'    = '202a7321066873fb3fa8c6ca83eba2b5964a091c366962f87ebd86332652430a'
    'diskio.h'    = '1c2b29f53e061c55d43b2e412c3a61320b2621bac7561a05e275514baa44785a'
    'LICENSE.txt' = '2576183a3e1c2d2f4b3628a7ef93c2f937879698abdd6d554dd718e79062e079'
}
$fonte = Join-Path $PSScriptRoot 'fonte'
foreach ($f in $hashes.Keys) {
    $h = (Get-FileHash (Join-Path $fonte $f) -Algorithm SHA256).Hash
    if ($h -ne $hashes[$f]) { throw "A fonte $f foi alterada (SHA-256 diferente). Nada foi compilado." }
}

# 2. MSVC Build Tools pelo vswhere. Sem -requires: a instalacao pode estar marcada como incompleta.
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'Nao achei o vswhere. Instale o Visual Studio Build Tools com C++.' }
$vcvars = & $vswhere -all -products * -property installationPath |
    ForEach-Object { Join-Path $_ 'VC\Auxiliary\Build\vcvars64.bat' } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $vcvars) { throw 'Nao achei o compilador C++ (vcvars64.bat).' }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ps2kit-fatfs-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory $tmp)
try {
    # 3. Copia temporaria; as opcoes mudam so na copia do ffconf.h.
    Copy-Item (Join-Path $fonte '*.c'), (Join-Path $fonte '*.h'), (Join-Path $PSScriptRoot 'fatfs_ref.c') $tmp
    $conf = [IO.File]::ReadAllText((Join-Path $tmp 'ffconf.h'))
    $opcoes = [ordered]@{ FF_USE_MKFS = 1; FF_USE_LABEL = 1; FF_CODE_PAGE = 437; FF_MULTI_PARTITION = 1 }
    foreach ($o in $opcoes.Keys) {
        $re = [regex]"(?m)^#define $o(\s+)\d+"
        if ($re.Matches($conf).Count -ne 1) { throw "Nao achei a opcao $o no ffconf.h." }
        $conf = $re.Replace($conf, "#define $o`${1}$($opcoes[$o])")
    }
    [IO.File]::WriteAllText((Join-Path $tmp 'ffconf.h'), $conf)

    $bat = Join-Path $tmp 'compilar.bat'
    [IO.File]::WriteAllLines($bat, @(
        '@echo off', "call `"$vcvars`" >nul || exit /b 1", 'cd /d "%~dp0"',
        'cl /nologo /W3 /O2 /utf-8 /D_CRT_SECURE_NO_WARNINGS ff.c fatfs_ref.c /Fe:fatfs_ref.exe'))
    $ErrorActionPreference = 'Continue'
    & cmd.exe /d /c $bat | Out-Host
    $ok = $LASTEXITCODE -eq 0
    $ErrorActionPreference = 'Stop'
    if (-not $ok) { throw 'A compilacao falhou.' }
    $exe = Join-Path $tmp 'fatfs_ref.exe'

    [void](New-Item -ItemType Directory -Force $Destino)
    $Destino = (Resolve-Path $Destino).Path
    $utf8 = New-Object Text.UTF8Encoding $false

    # 4. Formatacao completa num arquivo esparso (apagado pelo proprio programa ao fechar).
    #    nome; setores da particao; bytes por cluster; rotulo
    $casos = @(
        @('33gib',   (33 * 2097152),          32768, 'PS2'),
        @('64gib',   (64 * 2097152),          32768, 'PS2'),
        @('128gib',  (128 * 2097152),         32768, 'PS3'),
        @('1024gib', (1024 * 2097152),        32768, 'PS2'),
        @('2047gib', ([long]2047 * 2097152),  32768, 'PS2'),
        @('257mib-4k',    (257 * 2048),       4096,  'PS2'),
        @('58591mib-64k', (58591 * 2048),     65536, 'JOGOS_PS2 1')
    )
    foreach ($c in $casos) {
        $img = Join-Path $tmp "$($c[0]).img"
        $saida = & $exe formatar $img $c[1] 2048 $c[2] $c[3]
        if ($LASTEXITCODE -ne 0) { throw "A FatFs falhou em $($c[0])." }
        [IO.File]::WriteAllText((Join-Path $Destino "fatfs-$($c[0]).txt"), (($saida -join "`n") + "`n"), $utf8)
        Write-Host "ok $($c[0])"
    }

    # 5. Varredura so da conta (na memoria, sem arquivo): limites e tamanhos com semente fixa.
    $linhas = New-Object Collections.Generic.List[string]
    $rnd = New-Object Random 20261202
    foreach ($cl in 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536) {
        $s = $cl / 512
        $tam = New-Object Collections.Generic.List[long]
        # Em volta do minimo (65525 clusters), do maximo (0x0FFFFFF5 clusters) e do fim da tabela do MBR.
        foreach ($k in 0..24) { $tam.Add([long](65525 + 8 * $k) * $s + 1030 + 40 * $k) }
        foreach ($k in -70000, -300, -140, -120, -2, -1, 0, 1, 2) { $tam.Add(([long]0x0FFFFFF5 + $k) * $s) }
        $tam.Add([long]4294967295 - 2048)
        foreach ($k in 1..40) { $tam.Add([long](66 * 1024 * $s + $rnd.NextDouble() * (4294965000 - 66 * 1024 * $s))) }
        foreach ($t in $tam) {
            if ($t + 2048 -gt 4294967295) { continue }
            $l = & $exe layout - $t 2048 $cl PS2
            if ($LASTEXITCODE -ne 0) { throw "A FatFs falhou na conta de $t setores, cluster $cl." }
            $linhas.Add($l)
        }
    }
    [IO.File]::WriteAllText((Join-Path $Destino 'fatfs-layouts.txt'), (($linhas -join "`n") + "`n"), $utf8)
    Write-Host "ok varredura: $($linhas.Count) linhas"
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
