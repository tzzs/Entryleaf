# The only transferable data are two encrypted files generated from constants in StorageChecks.cs.
[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(ParameterSetName='Produce', Mandatory)][switch]$Produce,
    [Parameter(ParameterSetName='Foreign', Mandatory)][switch]$Foreign
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'Requires Windows DPAPI' }
if (($Produce -or $Foreign) -and ($env:GITHUB_ACTIONS -ne 'true' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$env:RUNNER_TEMP)) {
    throw 'Cross-host fixtures require a disposable GitHub-hosted runner'
}
$source = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..\obj\windows-sdk").Path
dotnet build "$PSScriptRoot\Entryleaf.StorageChecks.csproj" -c Release -p:UseSharedCompilation=false --source $source
if ($LASTEXITCODE) { throw 'Cannot build storage checks' }
$check = "$PSScriptRoot\bin\Release\net10.0-windows\Entryleaf.StorageChecks.dll"
function Invoke-StorageCheck([string[]]$Parameters) {
    dotnet $check @Parameters
    if ($LASTEXITCODE) { throw "Storage check failed ($($Parameters[0]))" }
}

$names = 'synthetic.dpapi','synthetic.elbackup'
if ($Produce -or $Foreign) {
    $dir = Join-Path $env:RUNNER_TEMP 'entryleaf-transport'
} else {
    $dir = Join-Path ([IO.Path]::GetTempPath()) "entryleaf-transport-$([guid]::NewGuid().ToString('N'))"
}
if ($Foreign) {
    foreach ($name in $names) {
        $file = Get-Item -LiteralPath (Join-Path $dir $name)
        if ($file.Length -le 32 -or $file.Length -ge 4096 -or $file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Unexpected runner fixture'
        }
        $expected = if ($name -eq 'synthetic.dpapi') { $env:DPAPI_HASH } else { $env:BACKUP_HASH }
        if (!$expected -or (Get-FileHash -LiteralPath $file.FullName).Hash -cne $expected) {
            throw 'Transferred bytes differ from the positive control'
        }
    }
    Invoke-StorageCheck @('read-foreign',$dir)
} else {
    if (Test-Path -LiteralPath $dir) { throw 'Fixture directory already exists' }
    & "$PSScriptRoot\check-power.ps1" -Mode SelfTest
    Invoke-StorageCheck 'drill'
    Invoke-StorageCheck 'faults'
    Invoke-StorageCheck @('create',$dir)
    Invoke-StorageCheck @('read-local',$dir)
    # Exercise the attributes of a pair copied from read-only guest media. Only touch
    # the two files we just generated, never fixtures supplied by another machine.
    $generated = @($names | ForEach-Object { Get-Item -LiteralPath (Join-Path $dir $_) })
    $before = @($generated | Get-FileHash | ForEach-Object Hash)
    try {
        foreach ($item in $generated) { $item.IsReadOnly = $true }
        Invoke-StorageCheck @('read-local',$dir)
        for ($i = 0; $i -lt $generated.Count; $i++) {
            $item = Get-Item -LiteralPath $generated[$i].FullName
            if (!$item.IsReadOnly -or (Get-FileHash -LiteralPath $item.FullName).Hash -cne $before[$i]) {
                throw 'Read-only source changed'
            }
        }
        'PASS | read-only inputs unchanged, scratch files removed'
    } finally {
        foreach ($item in $generated) { $item.IsReadOnly = $false }
    }
}
node "$PSScriptRoot\verify-synthetic.mjs" $dir
if ($LASTEXITCODE) { throw 'Independent backup verification failed' }
if ($Produce) {
    if (!$env:GITHUB_OUTPUT) { throw 'Missing output file' }
    foreach ($name in $names) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $dir $name)).Hash
        "$([IO.Path]::GetExtension($name).Substring(1))=$hash" >> $env:GITHUB_OUTPUT
    }
} elseif (!$Foreign) {
    foreach ($name in $names) { [IO.File]::Delete((Join-Path $dir $name)) }
    [IO.Directory]::Delete($dir)
}
