# Only the opt-in Partner configuration includes the two-process demo.
param([ValidateSet('data','ui','demo')][string]$Mode='data',[switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
foreach($path in @('obj','obj\kdbx-check','obj\kdbx-check\temp','obj\partner-host','obj\partner-build','preview','preview\partner','test','test\partner','bin','bin\Partner')){
    if(!(Test-Path -LiteralPath $path)){New-Item -ItemType Directory -Path $path|Out-Null}
    if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'No linked folders'}
}
$env:TMP=$env:TEMP=(Resolve-Path 'obj\kdbx-check\temp').Path
if(!$NoBuild){
    dotnet build test\partner\GardenDesk.csproj -c Release -p:UseSharedCompilation=false -v:minimal
    if ($LASTEXITCODE -ne 0){throw 'Host build failed'}
    $source='namespace Entryleaf; internal static class VerifiedHost {'
    foreach($item in @{Exe='exe';Dll='dll';Deps='deps.json';Runtime='runtimeconfig.json'}.GetEnumerator()){
        $file="obj\partner-host\GardenDesk.$($item.Value)"
        if((Get-Item -LiteralPath $file).LinkType){throw 'No linked binaries'}
        $hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        $source+='internal const string '+$item.Key+'="'+$hash+'";'
    }
    $generated='obj\partner-build\VerifiedHost.g.cs'
    if((Test-Path -LiteralPath $generated) -and (Get-Item -LiteralPath $generated).LinkType){throw 'No linked source'}
    ($source+'}')|Set-Content -LiteralPath $generated -Encoding ascii
    dotnet build Entryleaf.csproj -c Partner --no-restore -p:UseSharedCompilation=false -v:minimal
    if ($LASTEXITCODE -ne 0){throw 'Provider build failed'}
}
$program='.\bin\Partner\Kdbx\net10.0-windows\Entryleaf.exe'
$report="preview\partner\$Mode.txt"
if((Test-Path -LiteralPath $report) -and (Get-Item -LiteralPath $report).LinkType){throw 'No linked report'}
Set-Content -LiteralPath $report -Value 'Not run in this attempt' -Encoding utf8
$provider=Start-Process -FilePath $program -ArgumentList '--partner',$Mode -WindowStyle Hidden -WorkingDirectory $PWD -Wait -PassThru
Get-Content -LiteralPath $report
exit $provider.ExitCode
