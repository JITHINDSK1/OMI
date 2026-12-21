# Offline extraction only. Never start the production installer or touch Windows trust.
param([Parameter(Mandatory=$true)][string]$Installer)
$ErrorActionPreference="Stop"
$exe=(Resolve-Path $Installer).Path
$setup=[Reflection.Assembly]::LoadFile($exe)
$method=$setup.GetType("OmiSetup.SetupForm").GetMethod("ExtractResource",[Reflection.BindingFlags]"NonPublic,Static")
$dir=New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("omi-extract-"+[guid]::NewGuid()))
$target=[IO.Path]::Combine($dir.FullName,"test.bin")
try {
    [IO.File]::WriteAllText($target,"previous installation")
    $before=(Get-FileHash $target).Hash
    try { $method.Invoke($null,@("missing",$target)); throw "Missing payload accepted" }
    catch { if($_.Exception.InnerException -isnot [IO.InvalidDataException]){throw} }
    $handle=[IO.File]::Open($target,"Open","Read","None")
    try {
        try { $method.Invoke($null,@("OMI.exe",$target)); throw "Replaced locked file" }
        catch { if($_.Exception.InnerException -isnot [IO.IOException]){throw} }
    } finally { $handle.Dispose() }
    if((Get-FileHash $target).Hash -ne $before -or @(Get-ChildItem $dir -Filter '*.tmp').Count){throw 'Failure changed old payload or leaked temp files'}
    $method.Invoke($null,@("OMI.exe",$target))
    if((Get-FileHash $target).Hash -ne (Get-FileHash (Join-Path (Split-Path $exe) "OMI.exe")).Hash){throw "Embedded binary mismatch"}
    'Missing and locked payload recovery and subsequent replacement passed.'
} finally {
    if(Test-Path -LiteralPath $target){[IO.File]::Delete($target)}
    if(!(Get-ChildItem $dir -Force)){[IO.Directory]::Delete($dir.FullName)}
}
