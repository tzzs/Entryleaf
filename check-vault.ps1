# Each run has its own KDBX directory. Only generator-owned test sets are supported.
param([switch]$DataOnly, [switch]$Quoted, [switch]$Batch, [switch]$Management)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$id=[Guid]::NewGuid().ToString('N')
$app='.\bin\Release\Kdbx\net10.0-windows\Entryleaf.exe'
if (!(Test-Path -LiteralPath $app -PathType Leaf)) { throw 'Build Entryleaf first' }
if (($Quoted -and $Batch) -or ($Management -and ($Batch -or $Quoted))) { throw 'Select one test set' }
if ($Management) {
    $uiMode='--check-management'
    $dataMode='--check-management-data'
    $report='.\preview\compact-management'
    node .\browser-fixtures.mjs --batch --check
} elseif ($Batch) {
    $uiMode='--check-batch'
    $dataMode='--check-batch-data'
    $report='.\preview\compact-batch'
    node .\browser-fixtures.mjs --batch --check
} elseif ($Quoted) {
    $uiMode='--check-quoted'
    $dataMode='--check-quoted-data'
    $report='.\preview\compact-vault-quoted'
    node .\browser-fixtures.mjs --quoted --check
} else {
    $uiMode='--check-vault'
    $dataMode='--check-data'
    $report='.\preview\compact-vault'
    node .\browser-fixtures.mjs --check
}
if ($LASTEXITCODE -ne 0) { throw 'Missing or altered generated fixtures. No UI started.' }
foreach($phase in @('create','reopen','verify')){
    if ($DataOnly) {
        $prefix='data-'
        dotnet ([IO.Path]::ChangeExtension($app,'dll')) $dataMode $phase $id
        $result=$LASTEXITCODE
    } else {
        $prefix=''
        $child = Start-Process -FilePath $app -ArgumentList $uiMode,$phase,$id -WorkingDirectory $PWD -PassThru -Wait
        $result=$child.ExitCode
    }
    if ($result -eq 2) { throw 'Test mode unavailable. Rebuild Entryleaf first.' }
    Get-Content -LiteralPath (Join-Path $report "$prefix$phase.txt")
    if($result -ne 0){throw "Phase $phase exited $result"}
}
'Three separate processes passed.'
