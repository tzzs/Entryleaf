# Optical media only. This script cannot power off a VM or the host.
param([Parameter(Mandatory)][ValidateSet('Hold','Verify')][string]$Mode)
$ErrorActionPreference = 'Stop'
$media = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($PSScriptRoot))
if ($env:COMPUTERNAME -cne 'ENTRYLEAF-QA' -or $media.DriveType -ne 'CDRom' -or
    $media.VolumeLabel -cne 'ENTRYLEAF_QA' -or (Get-CimInstance Win32_ComputerSystem).Manufacturer -notlike 'VMware*') {
    throw 'Requires the isolated VMware test guest and read-only test media'
}
$probe = (Resolve-Path -LiteralPath "$PSScriptRoot\Entryleaf.StorageChecks.exe").Path
$phases = @('vault-write','vault-flushed','vault-replaced','rotate-write','rotate-flushed','rotate-replaced',
    'backup-write','backup-flushed','backup-stored','transfer')
$folder = Join-Path ([IO.Path]::GetTempPath()) 'Entryleaf-PowerTest'
$manifest = Join-Path $folder 'checkpoints.json'
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime()
if ($Mode -eq 'Hold') {
    if (Test-Path -LiteralPath $folder) { throw 'Use a clean test guest' }
    $null = New-Item -ItemType Directory -Path $folder
    $jobs = @{}
    $ids = @{}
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
    $json = @{ Boot = $boot.ToFileTimeUtc().ToString(); Cases = $ids } | ConvertTo-Json
    $bytes = [Text.Encoding]::ASCII.GetBytes($json)
    $stream = [IO.File]::Open($manifest,'CreateNew','Write','None')
    try { $stream.Write($bytes,0,$bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
    "READY $ready"
    # Normal process exit is not a power test.
    while (!($jobs.Values | Where-Object HasExited)) { Start-Sleep -Milliseconds 250 }
    throw 'Checkpoint wait expired or a test process exited'
}
$run = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
if ($boot -le [datetime]::FromFileTimeUtc([long]$run.Boot).AddSeconds(2)) { throw 'A different boot is required' }
$unexpected = Get-WinEvent -FilterHashtable @{ LogName='System'; ProviderName='Microsoft-Windows-Kernel-Power'; Id=41; StartTime=$boot.AddSeconds(-5) } -MaxEvents 1
if (!$unexpected) { throw 'No unexpected restart event for this boot' }
foreach ($phase in $phases) {
    $id = $run.Cases.$phase
    if ($id -cnotmatch '^[0-9a-f]{32}$') { throw 'Bad case ID' }
    & $probe power verify $phase $id
    if ($LASTEXITCODE -ne 0) { throw "Unrecoverable data at $phase" }
}
"PASS | unexpected restart and $($phases.Count) recovered checkpoints"
