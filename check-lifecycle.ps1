# Runs only fixed synthetic sources inside a unique test vault. Never requests Windows Hello.
param([switch]$DataOnly)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$flow=[guid]::NewGuid().ToString('N')
$app='.\bin\Release\Kdbx\net10.0-windows\Entryleaf.exe'
if(!(Test-Path -LiteralPath $app -PathType Leaf)){throw 'Build Entryleaf first'}
$prefix=if($DataOnly){'data-'}else{''}
$folder=Join-Path $PWD 'preview\compact-login\sessions'
foreach($dir in @('preview','preview\compact-login',$folder)){
    if(!(Test-Path -LiteralPath $dir)){New-Item -ItemType Directory -Path $dir | Out-Null}
    if((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'No linked preview folders'}
}
foreach ($phase in @('create','open','verify')){
    $report=Join-Path $folder "$prefix$phase.txt"
    if((Test-Path -LiteralPath $report) -and (Get-Item -LiteralPath $report).LinkType){throw 'No linked reports'}
    Set-Content -LiteralPath $report -Value 'Not run in this attempt' -Encoding utf8
}
foreach ($phase in @('create','open','verify')){
 if($DataOnly){
    dotnet ([IO.Path]::ChangeExtension($app,'dll')) --check-lifecycle-data $phase $flow
    $result=$LASTEXITCODE
 }else{
    $child=Start-Process -FilePath $app -ArgumentList '--check-lifecycle',$phase,$flow -WorkingDirectory $PWD -PassThru -Wait
    $result=$child.ExitCode
 }
 Get-Content -LiteralPath ".\preview\compact-login\sessions\$prefix$phase.txt"
 if($result -ne 0){throw "Phase $phase failed with code $result"}
}
'Three separate processes passed.'
