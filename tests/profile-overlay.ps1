# SPDX-License-Identifier: GPL-3.0-or-later
param([ValidateRange(5, 120)][int]$SampleSeconds = 10, [ValidateRange(1, 60)][int]$WarmupSeconds = 5)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('omi-overlay-profile-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $work | Out-Null
$baseline = Join-Path $work 'baseline'
$current = Join-Path $work 'current'
New-Item -ItemType Directory -Path $current | Out-Null

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class OverlayProfileNative {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string windowClass, string title);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")]
    public static extern uint GetGuiResources(IntPtr process, uint flags);
}
"@

function Test-DemoRunning {
    try {
        $existing = [Threading.Mutex]::OpenExisting('OMI_Demo_SingleInstance')
        $existing.Dispose()
        return $true
    } catch [Threading.WaitHandleCannotBeOpenedException] {
        return $false
    }
}

function Get-OverlayValue([string]$Id) {
    $name = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('Profiling'))
    return "0|${name},24,24,90,10,${Id}:1:1000"
}

function Measure-OverlayCase([string]$Name, [string]$Exe, [bool]$Show, [string]$Config, [bool]$Expected) {
    if (Test-DemoRunning) { throw 'An OMI demo instance is already running in this Windows session.' }
    $showValue = $Show.ToString().ToLowerInvariant()
    $arguments = "--demo --hidden --set OverlayShow=$showValue --set SuppressOgh=false --set UpdateOnLaunch=false"
    if ($Config) { $arguments += ' --set "OverlayProfiles=' + $Config + '"' }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process -FilePath $Exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        Start-Sleep -Seconds $WarmupSeconds
        $process.Refresh()
        if ($process.HasExited) { throw "$Name exited before sampling." }
        $window = [OverlayProfileNative]::FindWindow('OmiNativeOverlay', 'OMI Overlay')
        if (($window -ne [IntPtr]::Zero) -ne $Expected) { throw "$Name native overlay window state did not match the configuration." }
        if ($Expected) {
            [uint32]$windowPid = 0
            [void][OverlayProfileNative]::GetWindowThreadProcessId($window, [ref]$windowPid)
            if ($windowPid -ne $process.Id) { throw "$Name found an overlay owned by another OMI instance." }
        }
        $startCpu = $process.TotalProcessorTime.TotalMilliseconds
        $startTime = $clock.Elapsed.TotalMilliseconds
        $samples = for ($i = 0; $i -lt $SampleSeconds; $i++) {
            Start-Sleep -Seconds 1
            $process.Refresh()
            [pscustomobject]@{ Working = $process.WorkingSet64; Private = $process.PrivateMemorySize64 }
        }
        $elapsed = $clock.Elapsed.TotalMilliseconds - $startTime
        [pscustomobject]@{
            Case = $Name
            WorkingSetMiB = [math]::Round((($samples.Working | Measure-Object -Average).Average / 1MB), 2)
            PrivateMiB = [math]::Round((($samples.Private | Measure-Object -Average).Average / 1MB), 2)
            PeakWorkingSetMiB = [math]::Round(($process.PeakWorkingSet64 / 1MB), 2)
            CpuOneCorePercent = [math]::Round((($process.TotalProcessorTime.TotalMilliseconds - $startCpu) / $elapsed * 100), 3)
            Handles = $process.HandleCount
            GdiObjects = [OverlayProfileNative]::GetGuiResources($process.Handle, 0)
        }
    } finally {
        if (!$process.HasExited) {
            try {
                $exitEvent = [Threading.EventWaitHandle]::OpenExisting('OMI_Demo_Exit')
                try { [void]$exitEvent.Set() } finally { $exitEvent.Dispose() }
            } catch [Threading.WaitHandleCannotBeOpenedException] {}
            if (!$process.WaitForExit(5000)) { $process.Kill(); [void]$process.WaitForExit(5000) }
        }
        $process.Dispose()
    }
}

if (Test-DemoRunning) { throw 'Close the existing OMI demo instance before profiling.' }
$archive = Join-Path $work 'baseline.zip'
git -C $root archive --format=zip --output=$archive v2.3.2
if ($LASTEXITCODE -ne 0) { throw 'Could not extract the v2.3.2 baseline.' }
Expand-Archive -LiteralPath $archive -DestinationPath $baseline
Copy-Item -LiteralPath @("$root\src", "$root\fonts") -Destination $current -Recurse
Copy-Item -LiteralPath @("$root\build.cmd", "$root\app.demo.manifest") -Destination $current
foreach ($version in @($baseline, $current)) {
    & (Join-Path $version 'build.cmd') preview | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Preview build failed in $version." }
}
$oldExe = Join-Path $baseline 'preview\OMI.exe'
$newExe = Join-Path $current 'preview\OMI.exe'
Measure-OverlayCase 'v2.3.2 disabled' $oldExe $false '' $false
Measure-OverlayCase 'v2.3.2 legacy HUD' $oldExe $true '' $true
Measure-OverlayCase 'Current disabled' $newExe $false (Get-OverlayValue 'ram.used') $false
Measure-OverlayCase 'Current enabled, blank' $newExe $true '' $false
Measure-OverlayCase 'Current RAM only' $newExe $true (Get-OverlayValue 'ram.used') $true
