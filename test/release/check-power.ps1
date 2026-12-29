# Optical media only. This script cannot power off a VM or the host.
param([Parameter(Mandatory)][ValidateSet('Hold','Verify','SelfTest')][string]$Mode)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$phases = @('restore-directory','restore-write','restore-flushed','restore-replaced',
    'vault-write','vault-flushed','vault-replaced','rotate-write','rotate-flushed','rotate-replaced',
    'backup-write','backup-flushed','backup-stored','transfer')

function New-PowerEvidence([datetime]$Boot, [datetime]$Started, [datetime]$Ready, $Cases) {
    # Start the clock before the first child. No checkpoint can expire before this deadline.
    @{ Version = 2; Boot = $Boot.ToFileTimeUtc().ToString(); Started = $Started.ToFileTimeUtc().ToString()
       Ready = $Ready.ToFileTimeUtc().ToString(); Expires = $Started.AddMinutes(4).ToFileTimeUtc().ToString()
       Cases = $Cases } | ConvertTo-Json
}

function Assert-PowerEvidence($Run, [datetime]$Boot, [datetime]$RestartEvent, [bool]$Invalid) {
    if ($Invalid -or $Run.Version -ne 2) { throw 'The hold was cancelled or expired, or its record is obsolete' }
    $previous = [datetime]::FromFileTimeUtc([long]$Run.Boot)
    $started = [datetime]::FromFileTimeUtc([long]$Run.Started)
    $ready = [datetime]::FromFileTimeUtc([long]$Run.Ready)
    $expires = [datetime]::FromFileTimeUtc([long]$Run.Expires)
    if ($started -le $previous -or $ready -lt $started -or $expires -ne $started.AddMinutes(4) -or
        $Boot -le $ready -or $Boot -ge $expires) { throw 'No new boot during the active checkpoint window' }
    if ($RestartEvent -le $ready -or $RestartEvent -lt $Boot.AddSeconds(-5) -or
        $RestartEvent -gt $Boot.AddMinutes(2)) { throw 'Restart event is not from the test boot' }
    $seen = @{}
    if (@($Run.Cases.PSObject.Properties).Count -ne $phases.Count) { throw 'Unexpected case count' }
    foreach ($phase in $phases) {
        $id = $Run.Cases.$phase
        if ($id -isnot [string] -or $id -cnotmatch '\A[0-9a-f]{32}\z' -or $seen.ContainsKey($id)) { throw 'Bad case ID' }
        $seen[$id] = $true
    }
}

if ($Mode -eq 'SelfTest') {
    # In-memory checks only. Never query a host boot record or start a power-test process here.
    $ids = @{}
    foreach ($phase in $phases) { $ids[$phase] = [guid]::NewGuid().ToString('N') }
    $start = [datetime]::UtcNow
    $boot = $start.AddMinutes(1)
    $json = New-PowerEvidence $start.AddHours(-1) $start $start.AddSeconds(25) $ids
    $valid = $json | ConvertFrom-Json
    Assert-PowerEvidence $valid $boot $boot.AddSeconds(3) $false
    $duplicate = $json | ConvertFrom-Json
    $duplicate.Cases.transfer = $duplicate.Cases.'vault-write'
    $extended = $json | ConvertFrom-Json
    $extended.Expires = $start.AddDays(1).ToFileTimeUtc().ToString()
    $badCases = @(
        { Assert-PowerEvidence $valid $boot $boot $true }
        { Assert-PowerEvidence $valid $start $start $false }
        { Assert-PowerEvidence $valid $start.AddMinutes(4) $start.AddMinutes(4) $false }
        { Assert-PowerEvidence $valid $boot $start $false }
        { Assert-PowerEvidence $valid $boot $boot.AddMinutes(3) $false }
        { Assert-PowerEvidence $duplicate $boot $boot $false }
        { Assert-PowerEvidence $extended $boot $boot $false }
        { Assert-PowerEvidence ([pscustomobject]@{ Boot = 0 }) $boot $boot $false }
    )
    foreach ($test in $badCases) {
        try { & $test } catch { continue }
        throw 'Accepted stale or incomplete power evidence'
    }
    "PASS | power evidence validator only (1 valid and $($badCases.Count) invalid records)"
    return
}

function Write-PowerRecord([string]$Path, [string]$Value) {
    $bytes = [Text.Encoding]::ASCII.GetBytes($Value)
    $stream = [IO.File]::Open($Path,'CreateNew','Write','None')
    try { $stream.Write($bytes,0,$bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
}

$media = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($PSScriptRoot))
if ($env:COMPUTERNAME -cne 'ENTRYLEAF-QA' -or $media.DriveType -ne 'CDRom' -or
    $media.VolumeLabel -cne 'ENTRYLEAF_QA' -or (Get-CimInstance Win32_ComputerSystem).Manufacturer -notlike 'VMware*') {
    throw 'Requires the isolated VMware test guest and read-only test media'
}
$probe = (Resolve-Path -LiteralPath "$PSScriptRoot\Entryleaf.StorageChecks.exe").Path
$folder = Join-Path ([IO.Path]::GetTempPath()) 'Entryleaf-PowerTest'
$manifest = Join-Path $folder 'checkpoints.json'
$invalid = Join-Path $folder 'invalid'
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime()
if ($Mode -eq 'Hold') {
    if (Test-Path -LiteralPath $folder) { throw 'Use a clean test guest' }
    $null = New-Item -ItemType Directory -Path $folder
    $jobs = @{}
    $ids = @{}
    $started = [datetime]::UtcNow
    foreach ($phase in $phases) {
        $ids[$phase] = [guid]::NewGuid().ToString('N')
        $jobs[$phase] = Start-Process -FilePath $probe -ArgumentList 'power','hold',$phase,$ids[$phase] -WindowStyle Hidden -PassThru
    }
    $limit = [datetime]::UtcNow.AddSeconds(75)
    do {
        $ready = 0
        foreach ($phase in $phases) {
            if ($jobs[$phase].HasExited) { throw "Premature exit at $phase" }
            $marker = Join-Path ([IO.Path]::GetTempPath()) "Entryleaf-power-$($ids[$phase])\ready"
            if ((Get-Content -LiteralPath $marker -Raw -ErrorAction SilentlyContinue) -ceq 'CHECKPOINT') { $ready++ }
        }
        if ($ready -eq $phases.Count) { break }
        if ([datetime]::UtcNow -gt $limit) { throw 'Not all checkpoints reached' }
        Start-Sleep -Milliseconds 200
    } while ($true)
    $deadline = $started.AddMinutes(4)
    try {
        Write-PowerRecord $manifest (New-PowerEvidence $boot $started ([datetime]::UtcNow) $ids)
        if ([datetime]::UtcNow -ge $deadline -or ($jobs.Values | Where-Object HasExited)) { throw 'Checkpoint lost' }
        "READY $ready | new boot required before $($deadline.ToString('o'))"
        while ([datetime]::UtcNow -lt $deadline -and !($jobs.Values | Where-Object HasExited)) {
            Start-Sleep -Milliseconds 250
        }
        throw 'Checkpoint wait expired or a test process exited'
    } finally {
        # A normal exit must invalidate the record before any unrelated future restart.
        Write-PowerRecord $invalid 'INVALID'
    }
}
$run = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
$unexpected = Get-WinEvent -FilterHashtable @{ LogName='System'; ProviderName='Microsoft-Windows-Kernel-Power'; Id=41; StartTime=$boot.AddSeconds(-5) } -MaxEvents 1
if (!$unexpected) { throw 'No unexpected restart event for this boot' }
Assert-PowerEvidence $run $boot $unexpected.TimeCreated.ToUniversalTime() (Test-Path -LiteralPath $invalid)
foreach ($phase in $phases) {
    $id = $run.Cases.$phase
    & $probe power verify $phase $id
    if ($LASTEXITCODE -ne 0) { throw "Unrecoverable data at $phase" }
}
"PASS | unexpected restart and $($phases.Count) recovered checkpoints"
