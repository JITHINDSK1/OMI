param([string]$Exe = "$PSScriptRoot\..\preview\OMI.exe")
$Exe = (Resolve-Path $Exe).Path
$ErrorActionPreference = 'Stop'
$asm = [System.Reflection.Assembly]::LoadFrom($Exe)
$flags = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'

$sandbox = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("omi-test-" + [guid]::NewGuid()))
$asm.GetType('Ohman.DataPaths').GetField('dataDir',$flags).SetValue($null, $sandbox.FullName)
function Assert-True($cond, $msg) {
    if (-not $cond) { throw "ASSERTION FAILED: $msg" }
}

# 1. Choice.Light / OfLight / LightMode / LightEffect mapping
$choiceT = $asm.GetType('Ohman.Choice')
Assert-True ($choiceT.GetMethod('OfLight', $flags).Invoke($null, @(1, 4)) -eq 5) "OfLight(1,4) must be 5 (Screen)"
Assert-True ($choiceT.GetMethod('LightMode', $flags).Invoke($null, @(5)) -eq 1) "LightMode(5) must be 1"
Assert-True ($choiceT.GetMethod('LightEffect', $flags).Invoke($null, @(5)) -eq 4) "LightEffect(5) must be 4"
Assert-True ($choiceT.GetMethod('OfLight', $flags).Invoke($null, @(2, 0)) -eq 6) "OfLight(2,0) must be 6 (Windows)"
Assert-True ($choiceT.GetMethod('LightMode', $flags).Invoke($null, @(6)) -eq 2) "LightMode(6) must be 2"

# 2. ScreenSampler pixel grid sampling (16x9): left=Red, mid=Green, right=Blue
$ssT = $asm.GetType('Ohman.ScreenSampler')
$ss = [Activator]::CreateInstance($ssT)
$pxField = $ssT.GetField('pixels', $flags)
$px = [int[]]$pxField.GetValue($ss)
for ($y = 0; $y -lt 9; $y++) {
    for ($x = 0; $x -lt 16; $x++) {
        $col = if ($x -le 5) { 0x00FF0000 } elseif ($x -le 10) { 0x0000FF00 } else { 0x000000FF }
        $px[$y * 16 + $x] = $col
    }
}
$pxField.SetValue($ss, $px)

$mSample = $ssT.GetMethod('SampleRegion', $flags)
$cLeft = $mSample.Invoke($ss, @(0, 5, 1, 7))
$cMid  = $mSample.Invoke($ss, @(6, 10, 1, 7))
$cRight = $mSample.Invoke($ss, @(11, 15, 1, 7))
Assert-True ($cLeft.R -gt 240 -and $cLeft.G -lt 10 -and $cLeft.B -lt 10) "Left region must sample Red"
Assert-True ($cMid.G -gt 240 -and $cMid.R -lt 10 -and $cMid.B -lt 10) "Middle region must sample Green"
Assert-True ($cRight.B -gt 240 -and $cRight.R -lt 10 -and $cRight.G -lt 10) "Right region must sample Blue"

# 3. Engine StepDeviceEffect with effect=4 (Screen) + Zone Mask (exclude zone 0 static White)
$hw = [Activator]::CreateInstance($asm.GetType('Ohman.DemoHardware'))
$settType = $asm.GetType('Ohman.Settings')
$settings = [Activator]::CreateInstance($settType)
$settings.NoPersist = $true
$engT = $asm.GetType('Ohman.Engine')
$eng = $engT.GetConstructor(@($asm.GetType('Ohman.IHardware'), $settType)).Invoke(@($hw, $settings))
$settings.SyncWinPower = $false
$eng.Init($false)


$rgbT = $asm.GetType('Ohman.Rgb')
$rgbCtor = $rgbT.GetConstructor(@([byte],[byte],[byte]))
$base = [Array]::CreateInstance($rgbT, 4)
for ($i = 0; $i -lt 4; $i++) { $base.SetValue($rgbCtor.Invoke(@([byte]255, [byte]255, [byte]255)), $i) }
$engT.GetField('LightColors').SetValue($eng, $base)
$eng.SetLight(1, 4, $false) # Screen Sync
$eng.SetLightSpeed(5)
$eng.SetLightLevel(100)
$eng.SetLightEffectZones([int[]]@(1, 2, 3)) # Zone 0 stays static white, zones 1..3 sync screen!

$engT.GetMethod('StopEffect', $flags).Invoke($eng, @())
$engT.GetField('screenSampler', $flags).SetValue($eng, $ss)
$mask = [bool[]]$engT.GetField('lightEffectMask', $flags).GetValue($eng)
$mCnt = [int]$engT.GetField('lightEffectMaskCount', $flags).GetValue($eng)
$step = $engT.GetMethod('StepDeviceEffect', $flags)
$phase = 0.0
$fb = [Array]::CreateInstance($rgbT, 0)
$sb = [Array]::CreateInstance($rgbT, 0)
$lastSent = $null
$fail = 0
$args = @($engT.GetField('Light').GetValue($eng), $base, 4, 5, 100, $mask, $mCnt, $false, $true, $phase, $fb, $sb, $lastSent, $fail, $null, 'test')
$step.Invoke($eng, $args)
$out = [Array]$args[11] # scaledBuf

Assert-True ($out[0].R -eq 255 -and $out[0].G -eq 255 -and $out[0].B -eq 255) "Excluded zone 0 must hold static white"
Assert-True ($out[2].R -gt 200 -and $out[2].G -lt 40) "Zone 2 (Left) must sample screen Red"
Assert-True ($out[1].G -gt 200 -and $out[1].R -lt 40) "Zone 1 (Middle) must sample screen Green"

$engT.GetMethod('StopEffect', $flags).Invoke($eng, @())
$eng.Dispose()
Write-Output "SCREEN SYNC FUNCTIONAL TESTS PASSED"
