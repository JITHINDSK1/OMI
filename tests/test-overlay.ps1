# SPDX-License-Identifier: GPL-3.0-or-later
param([switch]$Native)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path -Parent $csc) 'WPF'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('omi-overlay-tests-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $dir | Out-Null
$exe = Join-Path $dir 'OverlayTests.exe'
Push-Location $root
try {
    $build = @{}
    foreach ($line in Get-Content build.cmd) {
        if ($line -match '^set (REFS|SRC)=(.*)$') { $build[$Matches[1]] = $Matches[2] }
    }
    $refs = $build.REFS.Replace('%WPF%', $wpf).Replace('"', '').Split(' ')
    & $csc /nologo /warn:1 /target:exe /platform:x64 /main:Ohman.OverlayTests "/out:$exe" $refs $build.SRC.Split(' ') tests\OverlayTests.cs tests\BoardCompatibilityTests.cs
    if ($LASTEXITCODE -ne 0) { throw "Overlay test build failed ($LASTEXITCODE)." }
    if ($Native) { & $exe --native } else { & $exe }
    if ($LASTEXITCODE -ne 0) { throw "Overlay tests failed ($LASTEXITCODE)." }
} finally {
    Pop-Location
}
