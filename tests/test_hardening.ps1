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

# 3. AutoTick NaN sensor safety (must not force 0 RPM when CpuTemp is NaN)
$demoT = $asm.GetType("Ohman.DemoHardware")
$engT = $asm.GetType("Ohman.Engine")
$hw = [Activator]::CreateInstance($demoT)
$s = $sType.GetMethod("Load", $flags).Invoke($null, @())
$sType.GetField("NoPersist", $flags).SetValue($s, $true)
$s.SyncWinPower = $false
$eng = $engT.GetConstructor(@($asm.GetType('Ohman.IHardware'), $sType)).Invoke(@($hw, $s))
$eng.Init($false)
$engT.GetField("CpuTemp", $flags).SetValue($eng, [double]::NaN)
$engT.GetField("GpuTemp", $flags).SetValue($eng, [double]::NaN)
$engT.GetField("smoothCpu", $flags).SetValue($eng, [double]::NaN)
$engT.GetField("smoothGpu", $flags).SetValue($eng, [double]::NaN)
$engT.GetMethod("AutoTick", $flags).Invoke($eng, @($true))
Assert-True (-not [bool]$engT.GetField("cpuZeroRpmActive", $flags).GetValue($eng)) "NaN CpuTemp must NOT activate cpuZeroRpmActive"
Assert-True (-not [bool]$engT.GetField("gpuZeroRpmActive", $flags).GetValue($eng)) "NaN GpuTemp must NOT activate gpuZeroRpmActive"
Write-Output "[PASS] 3. AutoTick NaN missing-sensor safety"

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
$sen = New-Object Ohman.Sensors
$eng.BindSensors($sen)
$snap = [Ohman.SensorSnapshot]::new()
$snap.CpuTemp = 35
$engT.GetMethod("OnSensorUpdate",$flags).Invoke($eng,@($snap))
$engT.GetMethod("AutoTick",$flags).Invoke($eng,@($true))
Assert-True ($engT.GetField("cpuZeroRpmActive",$flags).GetValue($eng)) "Fresh cool reading"
$engT.GetField("lastCpuSampleTicks",$flags).SetValue($eng,[long]([Diagnostics.Stopwatch]::GetTimestamp()-20*[Diagnostics.Stopwatch]::Frequency))
$engT.GetMethod("AutoTick",$flags).Invoke($eng,@($true))
Assert-True (!$engT.GetField("cpuZeroRpmActive",$flags).GetValue($eng)) "Stale sample cannot hold zero RPM"
$eng.BindSensors($null)
$sen.SkipGpu = $true
$sen.Start()
Start-Sleep -Milliseconds 500
$sen.Dispose()
$sen.Dispose()
$thread = $sen.GetType().GetField("worker",$flags).GetValue($sen)
Assert-True ($thread.Join(3000)) "Sensor thread shutdown"
foreach ($field in "nvmlMod","pdhQuery","pdhBuf") {
    Assert-True ($sen.GetType().GetField($field,$flags).GetValue($sen) -eq [IntPtr]::Zero) "Resource release $field"
}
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
foreach ($hold in 'GuardActive','Emergency71Active') {
    $eng.$hold = $true
    $prior = $s.Fan
    $eng.SetFan([Ohman.FanMode]::Manual, 1, 1, $false)
    Assert-True ($eng.$hold -and $s.Fan -eq $prior) "Fan change bypassed $hold"
    $eng.$hold = $false
}
Write-Output "[PASS] 4. Concurrent Engine command stress test (120 parallel mode/TDP/FanTick ops)"

# 5. StepDeviceEffect unchanged-frame skip test
$rgbT = $asm.GetType("Ohman.Rgb")
$rgbCtor = $rgbT.GetConstructor(@([byte], [byte], [byte]))
$base = [Array]::CreateInstance($rgbT, 4)
for ($i = 0; $i -lt 4; $i++) { $base.SetValue($rgbCtor.Invoke(@([byte]10, [byte]20, [byte]30)), $i) }
$step = $engT.GetMethod("StepDeviceEffect", $flags)
$fb = [Array]::CreateInstance($rgbT, 0)
$sb = [Array]::CreateInstance($rgbT, 0)
$lastSent = $null
$fail = 0
$phase = 0.0
# Effect 0 = static -> 1st call writes & caches lastSent; 2nd call with same phase skips SetColors (cb not invoked)
$lightDev = $engT.GetField("Light").GetValue($eng)
$args1 = @($lightDev, $base, 0, 3, 100, $null, 0, $false, $false, $phase, $fb, $sb, $lastSent, $fail, [Stress]::Count, 'test')
$step.Invoke($eng, $args1)
$cached = $args1[12]
Assert-True ($cached -ne $null -and $cached.Length -eq 4) "StepDeviceEffect must populate lastSent cache"
$args1[9] = 0.0
$step.Invoke($eng, $args1)
Assert-True ([Stress]::Frames -eq 1) "Unchanged frame must skip write"
Assert-True (![Ohman.Update]::Newer("v2.5.0-beta.2","2.4.4")) "Stable must reject beta 2"
Assert-True (![Ohman.Update]::Newer("v2.5.0-beta.1","2.4.3")) "Stable must reject beta"
Assert-True ([Ohman.Update]::Newer("v2.5.0","2.5.0-beta.1")) "Beta may upgrade to stable"
$eng.CpuTemp = 105
$engT.GetMethod("GuardTickLocked",$flags).Invoke($eng,@())
Assert-True ($eng.GuardActive -and $eng.Emergency71Active) "Simulated CPU ceiling must engage guards"
$eng.Dispose()
$eng.Post([Action]{throw "post-dispose work"})
Assert-True ($engT.GetField("work",$flags).GetValue($eng).Count -eq 0) "Queue must close"
Write-Output "[PASS] 5. StepDeviceEffect cache & Engine.Dispose()"
Write-Output "ALL HARDENING TESTS PASSED"
