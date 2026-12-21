# Run in a fresh Windows PowerShell STA process against an isolated preview.
param([Parameter(Mandatory=$true)][string]$Exe)
$ErrorActionPreference='Stop'
trap { Write-Output $_.Exception.ToString(); exit 1 }
Add-Type -AssemblyName PresentationFramework
$app=[Windows.Application]::new()
$path=(Resolve-Path $Exe).Path
$asm=[Reflection.Assembly]::LoadFrom($path)
if($asm.GetManifestResourceInfo('OMI.PresentMon')) { throw 'Use the preview binary.' }
$flags=[Reflection.BindingFlags]'Instance,NonPublic,Static'
$testDir=New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("omi-diagnosis-"+[guid]::NewGuid()))
$asm.GetType('Ohman.DataPaths').GetField('dataDir',$flags).SetValue($null,$testDir.FullName)
$settings=[Ohman.Settings]::new()
$settings.NoPersist=$true
$settings.SyncWinPower=$false
$settings.UpdateOnLaunch=$false
$engine=[Ohman.Engine]::new([Ohman.DemoHardware]::new(),$settings)
foreach ($mode in $settings.Modes) { $mode.CurveLevels=[int[]]::new([Ohman.Engine]::CurveTemps.Length) }
$engine.BiosOk=$true
$engine.FanCount=2
$sensors=[Ohman.Sensors]::new()
$sensors.SkipGpu=$true
$owner=[Ohman.MainWindow]::new($engine,$sensors,$null,$true)
$owner.Opacity=0
$owner.ShowInTaskbar=$false
$owner.Show()
$script:passed=$false
$clock=[Diagnostics.Stopwatch]::StartNew()
$timer=[Windows.Threading.DispatcherTimer]::new()
$timer.Interval=[TimeSpan]::FromMilliseconds(100)
$timer.Add_Tick({
    if($owner.OwnedWindows.Count -eq 0){return}
    $dialog=$owner.OwnedWindows[0]
    $box=$dialog.Content.Children[2]
    if($box.Text.Contains('DEMO / simulated hardware') -and $box.Text.Contains('sampling suspended') -and $box.IsReadOnly -and $dialog.Content.Children[0].Children[2].IsEnabled){
        $script:passed=$true
    }
    if($script:passed -or $clock.Elapsed.TotalSeconds -gt 10){$timer.Stop();$dialog.Close()}
})
try {
    $timer.Start()
    $owner.GetType().GetMethod('ShowDiagnosis',$flags).Invoke($owner,$null)
    if(!$script:passed){throw 'Diagnostic preview did not become ready.'}
    'WPF diagnostic preview and export availability passed.'
} finally {
    $timer.Stop()
    $owner.Hide()
    $sensors.Dispose()
    $engine.Dispose()
}
