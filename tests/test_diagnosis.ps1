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
$engine.Light=[Ohman.DemoLighting]::new()
$engine.LightColors=$engine.Light.GetColors()
$settings.Light=1
$settings.LightLevel=100
$settings.LightEffect=0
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
    foreach($id in "TgAnimations","TgDiskLogging"){
        $toggle=$owner.Content.FindName($id)
        if(!$toggle -or $toggle.IsChecked){throw "Missing or enabled default switch $id"}
    }
    $button=$owner.Content.FindName("BtnApplyKeyboard")
    if(!$button.IsEnabled){throw 'Keyboard Apply button unavailable'}
    $engine.Light.SetBacklight($false,0)
    $engine.Light.SetColors([Ohman.Rgb[]]::new(4))
    $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    for($i=0;$i -lt 50 -and $engine.Light.GetBacklight() -eq 0;$i++){Start-Sleep -Milliseconds 50}
    if($engine.Light.GetBacklight() -ne 228 -or [Ohman.Engine]::JoinColors($engine.Light.GetColors()) -ne [Ohman.Engine]::JoinColors($engine.LightColors)){throw 'Apply click failed to restore keyboard'}
    'WPF keyboard Apply button restored simulated device colors and backlight.'
    function Select-LightingMode([int]$index) {
        $mode=$owner.Content.FindName('KbdModeHost').Child.Children[0].Children[$index]
        $ev=[Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
        $ev.RoutedEvent=[Windows.UIElement]::MouseLeftButtonUpEvent
        $mode.RaiseEvent($ev)
    }
    function Invoke-LayerButton($panel,$label) {
        $control=$owner.Content.FindName($panel).Children | Where-Object { $_.Content -eq $label } | Select-Object -First 1
        if(!$control){throw "Missing layer control $label"}
        $control.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    }
    $base=[Ohman.Engine]::JoinColors($engine.LightColors)
    Select-LightingMode 7
    if($settings.LightEffect -ne 5 -or $owner.Content.FindName('LayerPalette').Children.Count -ne 12){throw 'Custom editor missing'}
    Invoke-LayerButton LayerColors 'Exclude color'
    Invoke-LayerButton LayerColors '+ Color'
    $owner.Content.FindName('TxtHex').Text='123456'
    Invoke-LayerButton LayerTabs '+ Layer'
    Invoke-LayerButton LayerOptions 'Wave'
    $owner.GetType().GetMethod('ApplyKbdEffectMask',$flags).Invoke($owner,[object[]](,[int[]](1,3)))
    if($settings.LightLayers -notmatch '!FF3030.*123456\|3:3:50:0:1,3:' -or [Ohman.Engine]::JoinColors($engine.LightColors) -ne $base){throw "Custom edits failed $($settings.LightLayers)"}
    $owner.GetType().GetMethod('SaveCurrentAsPreset',$flags).Invoke($owner,$null)
    $presets=[Ohman.LightPresetManager]::Load()
    $preset=$presets[$presets.Count-1]
    if($preset.Effect -ne 5 -or $preset.Layers -ne $settings.LightLayers){throw 'Layer preset round trip failed'}
    $settings.NoPersist=$false
    $settings.Save()
    $loaded=[Ohman.Settings]::Load()
    $settings.NoPersist=$true
    if($loaded.LightEffect -ne 5 -or $loaded.LightLayers -ne $preset.Layers){throw 'Custom settings round trip failed'}
    Invoke-LayerButton LayerColors 'Only this'
    if($settings.LightLayers -notmatch '00DFFF,!AB52FF'){throw 'Only this did not filter the other swatch'}
    Invoke-LayerButton LayerColors 'All colors'
    if($settings.LightLayers -ne $preset.Layers){throw 'Restoring colors changed the layer'}
    Select-LightingMode 1
    if($owner.Content.FindName('LayerEditor').Visibility -ne 'Collapsed'){throw 'Layer editor visible outside Custom'}
    'WPF Custom lighting, hex edits, layering, zone assignment and saved preset passed.'
    $engine.Board="8D26"
    $engine.Model="OMEN Gaming Laptop 16-ap0xxx"
    $settings.ModeIndex=0
    $refresh=$owner.GetType().GetMethod("RefreshFans",$flags)
    $manual=$owner.Content.FindName('FanSegHost').Child.Child.Children[1].Children[3]
    $refresh.Invoke($owner,@($false))
    if($manual.Visibility -ne 'Collapsed'){throw 'Quiet exposes Manual'}
    $settings.ModeIndex=1
    $engine.OnBattery=$true
    $refresh.Invoke($owner,@($false))
    if($manual.Visibility -ne 'Visible'){throw 'Balanced battery Manual hidden'}
    $ev=[Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
    $ev.RoutedEvent=[Windows.UIElement]::MouseLeftButtonUpEvent
    $manual.RaiseEvent($ev)
    if($settings.Fan -ne [Ohman.FanMode]::Manual -or $settings.ModeIndex -ne 1){throw 'Battery selection changed power mode'}
    $engine.OnBattery=$false
    'WPF Quiet Auto and Balanced battery Manual passed.'
    $settings.ModeIndex=3
    $settings.Fan=[Ohman.FanMode]::Manual
    $stopButton=$owner.Content.FindName("FanPresetsHost").Child.Child.Children[1].Children[0]
    foreach($attempt in 1..2){
        $settings.Fan1=33
        $settings.Fan2=33
        $click=[Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
        $click.RoutedEvent=[Windows.UIElement]::MouseLeftButtonUpEvent
        $stopButton.RaiseEvent($click)
        for($i=0;$i -lt 50 -and $settings.Fan1 -ne 0;$i++){Start-Sleep -Milliseconds 50}
        if($settings.Fan1 -ne 0 -or $settings.Fan2 -ne 0){throw "Fan Stop selection failed ($attempt)"}
        if($engine.AutoLevel1 -eq 0 -or $engine.AutoLevel2 -eq 0){throw "Fan Stop ignored missing sensors"}
    }
    'WPF repeated Fan Stop selection with missing sensors passed.'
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
