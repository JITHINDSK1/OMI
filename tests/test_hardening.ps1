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
Write-Output "Stable release persistence, power cap and channel tests passed"
