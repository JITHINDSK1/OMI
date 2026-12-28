param([string]$Exe = "$PSScriptRoot\..\preview\OMI.exe")
$Exe = (Resolve-Path $Exe).Path
$ErrorActionPreference = "Stop"
$asm = [System.Reflection.Assembly]::LoadFrom("$Exe")
$flags = [System.Reflection.BindingFlags]"Public,NonPublic,Instance,Static"

$sandbox = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("omi-test-" + [guid]::NewGuid()))
$asm.GetType('Ohman.DataPaths').GetField('dataDir',$flags).SetValue($null, $sandbox.FullName)
function Assert-True($cond, $msg) {
    if (-not $cond) { throw "ASSERTION FAILED: $msg" }
}

foreach ($file in "src/Setup.cs","install.cmd","uninstall.cmd","tools/sign.ps1") {
    $source = Get-Content (Join-Path "$PSScriptRoot\.." $file) -Raw
    Assert-True ($source -notmatch 'X509Store|addstore|Import-Certificate\b|Unblock-File|Zone\.Identifier|taskkill|Register-ScheduledTask|ConfigureAutostartTask|\.Kill\(') "Trust or forced termination in $file"
}
Assert-True (![Ohman.Update]::Newer("v3.0.2-rc.1","3.0.1")) "Victus test build must stay off stable channel"
Assert-True (![Ohman.Update]::Newer("v3.0.0-rc.1","2.5.0")) "Stable must reject RC"

$uiSource = Get-Content "$PSScriptRoot\..\src\Ui.cs" -Raw
Assert-True ($uiSource -notmatch 'SetAutostart\(true\)') "Startup requires an explicit toggle"

# 1. Update Authenticode signer pinning & downgrade check
$updT = $asm.GetType("Ohman.Update")
$verifyAuth = $updT.GetMethod("VerifyAuthenticode", $flags)
$newerM = $updT.GetMethod("Newer", $flags)
Assert-True ($verifyAuth.Invoke($null, @("$Exe")) -eq $true) "Signed OMI.exe must pass VerifyAuthenticode"
Assert-True ($verifyAuth.Invoke($null, @("$env:SystemRoot\System32\notepad.exe")) -eq $false) "Non-JITHINDSK1 signed binary (notepad.exe) must be rejected"
Assert-True ($newerM.Invoke($null, @("2.4.2", "2.4.3")) -eq $false) "Older version 2.4.2 must not be Newer than 2.4.3"
Assert-True ($newerM.Invoke($null, @("2.4.4", "2.4.3")) -eq $true) "2.4.4 must be Newer than 2.4.3"
Write-Output "[PASS] 1. Update signer pinning & downgrade protection"

# 2. Settings atomic write & .bak LKG recovery
$sType = $asm.GetType("Ohman.Settings")
$filePath = [string]$sType.GetField("File_", $flags).GetValue($null)
$bakPath = $filePath + ".bak"
$hadMain = Test-Path $filePath
$hadBak = Test-Path $bakPath
$origMain = if ($hadMain) { [System.IO.File]::ReadAllBytes($filePath) } else { $null }
$origBak = if ($hadBak) { [System.IO.File]::ReadAllBytes($bakPath) } else { $null }
try {
    $s1 = $sType.GetMethod("Load", $flags).Invoke($null, @())
    Assert-True (!$s1.DiskLogging -and !$s1.ReduceAnimationsAt60) "New switches must default off"
    [Ohman.Log]::Write("off")
    Assert-True (!(Test-Path -LiteralPath ([Ohman.Log]::Path))) "Default logging created a file"
    [Ohman.Log]::Enabled=$true
    [Ohman.Log]::Write("on")
    [Ohman.Log]::Enabled=$false
    $logPath=[Ohman.Log]::Path
    $oldLog=[IO.File]::ReadAllText($logPath)
    1..100 | ForEach-Object { [Ohman.Log]::Write("off") }
    Assert-True ($oldLog.Contains("on") -and [IO.File]::ReadAllText($logPath) -eq $oldLog) "Disabled log still changed"
    $s1.DiskLogging=$true
    $s1.ReduceAnimationsAt60=$true
    $s1.Save()
    $saved=[Ohman.Settings]::Load()
    Assert-True ($saved.DiskLogging -and $saved.ReduceAnimationsAt60) "New switches not persisted"
    $s1.DiskLogging=$false
    $s1.ReduceAnimationsAt60=$false
    Write-Output "[PASS] Logging opt-in, disabled write suppression and setting persistence"
    $s1.Key = [Ohman.KeyAction]::MaxFan
    $s1.Hotkeys = $false
    $s1.TrayTemp = $false
    $s1.Save()
    $s1.TrayTemp = $true
    $s1.Save()
    Assert-True (Test-Path $bakPath) "Atomic File.Replace must create .bak"
    $reloaded = [Ohman.Settings]::Load()
    Assert-True (!$reloaded.Hotkeys -and $reloaded.Key -eq [Ohman.KeyAction]::MaxFan) "Hotkey settings round trip"
    # Truncate main file to empty -> Load() must recover from .bak
    [System.IO.File]::WriteAllText($filePath, "")
    $sRec = $sType.GetMethod("Load", $flags).Invoke($null, @())
    Assert-True ($sRec -ne $null -and !$sRec.TrayTemp) "Recovered Settings must not be null"
    $sRec.Save()
    Assert-True ((Get-Item $filePath).Length -gt 0) "Recovered state must be persisted on save"
    Remove-Item -LiteralPath $filePath
    $sRec.Save()
    Assert-True (Test-Path $filePath) "Unchanged settings must recreate missing file"
    $sRec.Delete()
    Assert-True (!(Test-Path $bakPath) -and !(Test-Path $filePath) -and [Ohman.Settings]::Load().FirstRun) "Reset cannot revive backup"
} finally {
    if ($hadMain) { [System.IO.File]::WriteAllBytes($filePath, $origMain) } else { Remove-Item $filePath -Force -ErrorAction SilentlyContinue }
    if ($hadBak) { [System.IO.File]::WriteAllBytes($bakPath, $origBak) } else { Remove-Item $bakPath -Force -ErrorAction SilentlyContinue }
}
Write-Output "[PASS] 2. Settings atomic write & .bak LKG recovery"

$s = [Ohman.Settings]::new()
$s.Apply("TdpOffset","40")
Assert-True ($s.TdpOffset -eq 15) "Untrusted gain must clamp to 15 W"
$pm = [Ohman.ProfileManager]::Instance
$profile = New-Object Ohman.UserProfile
$profile.Name = "Test profile"
$profile.PowerGain = 40
$pm.Profiles.Add($profile)
$pm.Save()
$profilePath = Join-Path $sandbox.FullName 'profiles.json'
Remove-Item -LiteralPath $profilePath
$pm.Save()
Assert-True (Test-Path $profilePath) "Unchanged profiles must recreate missing file"
$pm.Profiles.Clear()
$pm.Load()
Assert-True ($pm.Profiles[0].Name -eq "Test profile" -and $pm.Profiles[0].PowerGain -eq 15) "Profile round trip and cap"
Assert-True (![Ohman.Update]::Newer("v2.5.0-beta.2","2.4.4")) "Stable must reject beta 2"
Assert-True (![Ohman.Update]::Newer("v2.5.0-beta.1","2.4.3")) "Stable must reject beta"
Assert-True ([Ohman.Update]::Newer("v2.5.0","2.5.0-beta.1")) "Beta may upgrade to stable"
Assert-True ([Ohman.Update]::Newer("2.5.0","2.4.4")) "Stable upgrade"
Assert-True ([Ohman.Update]::Newer("2.5.0","2.5.0-beta.3")) "Beta 3 upgrade"
Assert-True (![Ohman.Update]::Newer("2.5.1-beta.1","2.5.0")) "Reject future prereleases"
Assert-True (![Ohman.Update]::Newer("2.5.0","2.5.0")) "No repeated updates"
Write-Output "Stable release persistence, power cap and channel tests passed"

# Exercise the updater offline without staging or launching any files.
$release = [Ohman.Release]::new()
$release.Tag = [Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).ProductVersion
$verify = $updT.GetMethod("Verify", $flags)
$sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $Exe).Hash
Assert-True ($verify.Invoke($null,@($Exe,$release,$sha))) "Signed update with correct version and digest"
Assert-True (!$verify.Invoke($null,@($Exe,$release,('0' * 64)))) "Wrong SHA256 accepted"
$release.Tag = ($release.Tag -split '\.')[0..1] -join '.'
Assert-True (!$verify.Invoke($null,@($Exe,$release,$sha))) "Partial release version accepted"
Assert-True ([Ohman.Update]::Newer("v3.0.0","3.0.0-rc.1")) "RC must upgrade to stable"
Assert-True ([Ohman.Update]::Newer("v3.0.0","2.5.0")) "Stable upgrade from 2.5"
Assert-True (![Ohman.Update]::Newer("v3.0.0","3.0.0")) "Do not reinstall V3"
$release.Tag = '99.9.9'
Assert-True (!$verify.Invoke($null,@($Exe,$release,$sha))) "Wrong product version accepted"
Write-Output "[PASS] Offline signed update, checksum and version mismatch checks"

# Exercise the serialized command path on demo hardware only.
$sen = [Ohman.Sensors]::new()
$sen.SkipGpu = $true
try {
    $sen.Start()
    Start-Sleep -Milliseconds 500
} finally {
    $sen.Dispose()
}
$sen.Dispose()
$thread = $sen.GetType().GetField("worker",$flags).GetValue($sen)
Assert-True ($thread.Join(3000)) "Sensor thread shutdown"
foreach ($field in "pdhQuery","pdhBuf") {
    Assert-True ($sen.GetType().GetField($field,$flags).GetValue($sen) -eq [IntPtr]::Zero) "Resource release $field"
}
$s = [Ohman.Settings]::new()
$s.NoPersist = $true
$s.SyncWinPower = $false
$eng = [Ohman.Engine]::new([Ohman.DemoHardware]::new(),$s)
$eng.Init($false)
# 4. Concurrent Engine command stress test
# CLR tasks cannot execute a PowerShell script block without a runspace.
Copy-Item $Exe "$sandbox\OMI.dll"
Add-Type -ReferencedAssemblies "$sandbox\OMI.dll" -TypeDefinition @"
using System;
using System.Reflection;
using System.Threading.Tasks;
using Ohman;
public static class Stress {
    public static int Frames;
    public static Action<Rgb[]> Count = frame => Frames++;
    public static void Run(Engine e) {
        var tick = typeof(Engine).GetMethod("FanTick", BindingFlags.NonPublic | BindingFlags.Instance);
        var tasks = new Task[6];
        for (int i=0; i<tasks.Length; i++) tasks[i] = Task.Run(() => {
            for (int k=0; k<20; k++) {
                e.SetMode(k%3, false);
                e.SetTdpOffset(k%15, false);
                tick.Invoke(e, null);
            }
        });
        if (!Task.WaitAll(tasks, 15000)) throw new TimeoutException();
    }
}
"@
[Stress]::Run($eng)
Assert-True ($s.TdpOffset -le 15) "Power cap"
$eng.OnBattery = $false
$eng.Dispose()
Write-Output "[PASS] Sensor shutdown and concurrent demo command checks"
