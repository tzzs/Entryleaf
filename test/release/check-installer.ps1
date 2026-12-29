# Run after a self-contained publish. Use real registration only on a disposable hosted VM.
param(
    [Parameter(Mandatory)][string]$Compiler,
    [switch]$Hosted,
    [ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?(?:\+[A-Za-z0-9.-]+)?\z')][string]$PackageVersion,
    [ValidatePattern('\A[A-Fa-f0-9]{64}\z')][string]$SetupSha256
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Hosted -and ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:RUNNER_OS -ne 'Windows')) { throw 'Full installer checks require a disposable hosted Windows runner' }
if (!$IsWindows) { throw 'Windows required' }
if ([bool]$PackageVersion -ne [bool]$SetupSha256 -or ($PackageVersion -and !$Hosted)) {
    throw 'A packaged setup and its digest can only be tested together on a disposable hosted VM'
}
Set-Location -LiteralPath "$PSScriptRoot\..\.."
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$app = (Resolve-Path -LiteralPath '.\bin\publish\win-x64').Path
$root = [IO.Directory]::CreateTempSubdirectory('Entryleaf-setup-').FullName
Write-Host "Installer test directory $root"
$previous = Join-Path $root 'previous'
$target = Join-Path $root 'installed'
$old = '0.0.0-test.1'
$new = if ($PackageVersion) { $PackageVersion } else { '0.0.0-test.2' }
$bad = '0.0.0-bad-launcher'
$badFinal = '0.0.0-bad-final'
if ($new -in $old,$bad,$badFinal) { throw 'Choose a different installer test version' }
if ($Hosted) {
    $probe = (Resolve-Path -LiteralPath "$PSScriptRoot\bin\Release\net10.0-windows\Entryleaf.StorageChecks.dll").Path
    $userData = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Entryleaf'
    if (Test-Path -LiteralPath $userData) { throw 'Installer testing requires an unused runner profile' }
    $fixture = [guid]::NewGuid().ToString('N')
    $original = @{}
}
if ($PackageVersion) {
    $file = "Entryleaf-$new-win-x64-setup.exe"
    $setup = Get-Item -LiteralPath (Join-Path '.\dist' $file)
    if ($setup.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected installer link' }
    $copyPath = Join-Path $root $file
    [IO.File]::Copy($setup.FullName, $copyPath, $false)
    if ((Get-FileHash -LiteralPath $copyPath).Hash -ine $SetupSha256) { throw 'Packaged installer changed' }
    Write-Host "Using packaged installer $file SHA256 $SetupSha256"
}
dotnet publish Entryleaf.csproj -c Release -r win-x64 --self-contained true --no-restore "-p:Version=$old" -p:UseSharedCompilation=false -o $previous
if ($LASTEXITCODE) { throw 'Cannot build comparison application' }
if ((Get-FileHash "$previous\Entryleaf.dll").Hash -eq (Get-FileHash "$app\Entryleaf.dll").Hash) {
    throw 'Upgrade requires two different builds'
}
foreach ($version in $old,$new,$bad,$badFinal) {
    if ($PackageVersion -and $version -eq $new) { continue }
    $source = if ($version -eq $old) { $previous } else { $app }
    $options = @('/Q', "/DAppVersion=$version", "/DSourceDir=$source", "/DOutputDir=$root")
    if (!$Hosted -or $version -in $bad,$badFinal) { $options += '/DIsolatedInstallCheck=1' }
    if ($version -eq $bad) { $options += '/DTestBadLauncher=1' }
    if ($version -eq $badFinal) { $options += '/DTestFinalLauncher=1' }
    & $compilerPath @options .\installer\Entryleaf.iss
    if ($LASTEXITCODE) { throw 'Installer compilation failed' }
}

$launcherFailures = [ordered]@{
    digest = 'Final launcher digest mismatch. Launcher withheld.'
    lock = 'Cannot obtain exclusive access to the staged launcher'
    length = 'Unexpected staged launcher type or length'
    disposition = 'Cannot safely hold the staged launcher'
    conflict = 'Cannot safely publish verified launcher'
}

function Invoke-InstallerCheck([string]$Version, [string]$Step, [string]$BlockedFile, [string]$Fault) {
    $setup = Join-Path $root "Entryleaf-$Version-win-x64-setup.exe"
    $options = @('/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOICONS',
        '/NOCLOSEAPPLICATIONS', '/NORESTARTAPPLICATIONS', "/DIR=""$target""", "/LOG=""$root\$Step.log""")
    if ($Hosted -and $Version -notin $bad,$badFinal) { $options += '/CURRENTUSER' }
    if ($Version -eq $badFinal) {
        if (!$launcherFailures.Contains($Fault)) { throw 'Missing isolated launcher test' }
        $options += "/LauncherFault=$Fault"
    }
    $process = Start-Process -FilePath $setup -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -isnot [int]) { throw "Missing Setup exit code during $Step" }
    if ($Version -eq $bad) {
        $log = Get-Content -LiteralPath "$root\$Step.log" -Raw
        if (!$process.ExitCode -or (Test-Path -LiteralPath "$target\Entryleaf.exe") -or
            $log -notmatch 'Entryleaf runtime verified\. Checking staged launcher\.' -or
            $log -notmatch 'Verification of the source file failed|hash (is )?incorrect|hash mismatch|verification failed.*hash' -or
            $log -match 'Entryleaf installation verified') {
            throw 'Expected the staged launcher digest check to fail before publication'
        }
        Write-Host 'PASS | staged launcher mismatch, no executable published'
    } elseif ($Version -eq $badFinal) {
        $log = Get-Content -LiteralPath "$root\$Step.log" -Raw
        if ($process.ExitCode -ne 21 -or (Test-Path -LiteralPath "$target\Entryleaf.exe") -or
            !$log.Contains($launcherFailures[$Fault]) -or
            (Get-FileHash -LiteralPath "$target\Entryleaf.dll").Hash -cne (Get-FileHash -LiteralPath "$app\Entryleaf.dll").Hash -or
            $log -match 'Entryleaf installation verified') {
            throw "Launcher test did not fail safely during $Step"
        }
        $pending = @(Get-ChildItem -LiteralPath $target -File -Force -Filter 'is-*.tmp' |
            Where-Object { !$fragments.ContainsKey($_.FullName) })
        $expectedPending = if ($Fault -in 'lock','length','disposition') { 1 } else { 0 }
        if ($pending.Count -ne $expectedPending) { throw "Unexpected temporary files after $Step" }
        foreach ($file in $pending) {
            if ($file.Name -cnotmatch '^is-[A-F0-9]{10}\.tmp$' -or
                ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Get-FileHash -LiteralPath $file.FullName).Hash -cne (Get-FileHash -LiteralPath "$app\Entryleaf.exe").Hash) {
                throw "Unverified temporary file after $Step"
            }
        }
        Write-Host "PASS | launcher failure ($Fault), exit 21, launcher withheld, installed DLL unchanged, exact temporary copies=$expectedPending"
    } elseif ($BlockedFile) {
        $expected = "Upgrade stopped before replacing files: $BlockedFile"
        if (!$process.ExitCode -or !(Select-String -LiteralPath "$root\$Step.log" -SimpleMatch $expected -Quiet)) {
            throw 'Locked-file upgrade did not stop as expected'
        }
    } elseif ($process.ExitCode) { throw "Setup failed during $Step ($($process.ExitCode))" }
    elseif (!(Select-String -LiteralPath "$root\$Step.log" -SimpleMatch 'Entryleaf installation verified' -Quiet) -or
        (Select-String -LiteralPath "$root\$Step.log" -SimpleMatch 'Exception message:' -Quiet)) {
        throw "Setup skipped verification or suppressed an error during $Step"
    }
}

function Assert-InstallerFixture([string]$Step) {
    if (!$Hosted) { return }
    if ($original.Count -ne 2 -or (Get-Item -LiteralPath $userData).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Missing or redirected profile after $Step"
    }
    foreach ($path in $original.Keys) {
        if ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint -or
            (Get-FileHash -LiteralPath $path).Hash -cne $original[$path]) {
            throw "Installer changed synthetic vault or backup after $Step"
        }
    }
    dotnet $probe installer-fixture verify $fixture
    if ($LASTEXITCODE) { throw "Could not open and recover installer fixture after $Step" }
    Write-Host "PASS | same vault and backup unchanged, opened and restored after $Step"
}

# Show the shape of an unexpected file without printing user paths or contents.
# Reporting a file never exempts it from the install or repair checks.
function Write-SetupFileSummary([IO.FileInfo]$File, [string]$Phase) {
    $kind = if ($File.Name -cmatch '^is-[A-Z0-9]{10}\.tmp$') { 'inno-temp' }
        elseif ($File.Name -ieq 'Entryleaf.pdb') { 'symbols' }
        elseif ($File.Extension -ieq '.tmp') { 'other-temp' }
        else { 'unknown' }
    $location = if ($File.DirectoryName -eq $target) { 'root' } else { 'subdirectory' }
    Write-Host "Installer $Phase | $location $kind bytes=$($File.Length) attributes=$([int]$File.Attributes)"
}

# A hard stop can leave a preallocated Inno write in the installation root.
# Setup must not delete a partial file on a heuristic. Only the disposable test
# can compare the before/after inventory, installer log and time of interruption.
# Remember the inspected bytes so this can never excuse a new file after repair.
$fragments = @{}
function Record-InterruptedWrites([string[]]$Before, [string]$LogPath, [datetime]$Started, [datetime]$Stopped) {
    $payload = Get-ChildItem -LiteralPath $app -File -Force | Where-Object Extension -ne '.pdb'
    $last = Select-String -LiteralPath $LogPath -Pattern 'Dest filename: (.+)$' | Select-Object -Last 1
    $destination = if ($last) { $last.Matches[0].Groups[1].Value } else { '' }
    $preallocated = $false
    foreach ($file in Get-ChildItem -LiteralPath $target -File -Force -Filter 'is-*.tmp') {
        # Never refresh an earlier fingerprint. Each repair must preserve it.
        if ($fragments.ContainsKey($file.FullName) -or $file.FullName -in $Before) { continue }
        if ($file.FullName -ne $unrelated) { Write-SetupFileSummary $file 'interrupted' }
        if ($file.Name -cnotmatch '^is-[A-Z0-9]{10}\.tmp$' -or $file.FullName -eq $unrelated -or
            ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $file.Length -gt 32MB) { continue }
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $used = $bytes.Length
        while ($used -and !$bytes[$used-1]) { $used-- }
        if (!$used) {
            # Before the first decompressed block, Inno has already allocated
            # the full file. There is no prefix to identify, so require the
            # exact active package entry and a newly created, nonempty file.
            if ($bytes.Length -lt 4096 -or $file.CreationTimeUtc -lt $Started -or
                $file.CreationTimeUtc -gt $Stopped -or $file.LinkType) { continue }
            $active = @($payload | Where-Object {
                $_.Length -eq $bytes.Length -and (Join-Path $target $_.Name) -ieq $destination
            })
            if ($active.Count -ne 1) { continue }
            if ($preallocated) { throw 'Multiple preallocations for one interrupted file' }
            $preallocated = $true
            $fragments[$file.FullName] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
            Write-Host "Verified new all-zero preallocation of $($active[0].Name) at interruption ($used nonzero bytes, length $($bytes.Length))"
            continue
        }
        # For partial data require an exact package prefix and only zeroes after it.
        if ($used -lt 4096 -or $used -eq $bytes.Length) { continue }
        foreach ($source in $payload) {
            if ($source.Length -ne $bytes.Length) { continue }
            $expected = [IO.File]::ReadAllBytes($source.FullName)
            if ([Linq.Enumerable]::SequenceEqual($expected, $bytes)) { continue }
            [Array]::Clear($expected, $used, $expected.Length - $used)
            if ([Linq.Enumerable]::SequenceEqual($expected, $bytes)) {
                $fragments[$file.FullName] = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                Write-Host "Interrupted temporary write of $($source.Name), $used bytes before zero padding"
                break
            }
        }
    }
}

# The window between preallocation and the first block is too short to hit
# reliably by timing a real interruption. Exercise it separately with a fixture.
function Test-PreallocationCheck {
    $target = (New-Item -ItemType Directory -Path (Join-Path $root 'preallocation-check')).FullName
    $fragments = @{}
    $unrelated = Join-Path $target 'is-QA12345678.tmp'
    $temp = Join-Path $target 'is-QA12345679.tmp'
    $log = Join-Path $root 'preallocation-check.log'
    $data = [byte[]]::new((Get-Item -LiteralPath "$app\Entryleaf.dll").Length)
    [IO.File]::WriteAllBytes($temp, $data)
    $created = (Get-Item -LiteralPath $temp).CreationTimeUtc
    $start = $created.AddSeconds(-1)
    $end = $created.AddSeconds(1)
    $line = "Dest filename: $target\Entryleaf.dll"
    [IO.File]::WriteAllLines($log, @($line, "Dest filename: $target\other.bin"))
    Record-InterruptedWrites @() $log $start $end
    [IO.File]::WriteAllText($log, $line)
    Record-InterruptedWrites @($temp) $log $start $end
    Record-InterruptedWrites @() $log $end $end.AddSeconds(1)
    $data[0] = 1
    [IO.File]::WriteAllBytes($temp, $data)
    Record-InterruptedWrites @() $log $start $end
    if ($fragments.Count) { throw 'Unrelated temporary file accepted' }
    $data[0] = 0
    [IO.File]::WriteAllBytes($temp, $data)
    Record-InterruptedWrites @() $log $start $end
    if ($fragments.Count -ne 1 -or $fragments[$temp] -cne (Get-FileHash -LiteralPath $temp).Hash) {
        throw 'Failed to recognize the controlled preallocation'
    }
    Write-Host 'PASS | synthetic preallocation, wrong target, existing file, wrong time and altered bytes'
}

# Opening the destination DLL to poll its digest races Setup's exclusive
# preflight. Read only its per-round log until Inno reports the rename.
function Test-AssemblyRecorded([string]$LogPath, [string]$AssemblyPath) {
    if (![IO.File]::Exists($LogPath)) { return $false }
    $stream = [IO.File]::Open($LogPath, 'Open', 'Read', 'ReadWrite, Delete')
    try {
        $reader = [IO.StreamReader]::new($stream)
        try { $log = $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
    $entry = "Dest filename: $AssemblyPath" + [Environment]::NewLine
    $offset = $log.LastIndexOf($entry, [StringComparison]::OrdinalIgnoreCase)
    if ($offset -lt 0) { return $false }
    $offset += $entry.Length
    $installed = $log.IndexOf('Successfully installed the file.', $offset, [StringComparison]::Ordinal)
    $next = $log.IndexOf('Dest filename: ', $offset, [StringComparison]::OrdinalIgnoreCase)
    return $installed -ge 0 -and ($next -lt 0 -or $installed -lt $next)
}

function Stop-TestUpgrade([int]$Round, [int]$DelayMs) {
    # Only the installer we just built, in a disposable hosted VM. Keep the process
    # handle open to avoid acting on a recycled PID. Never kill a process by name.
    if (!$Hosted) { throw 'Requires a disposable installer test VM' }
    $name = "Entryleaf-$new-win-x64-setup"
    $nextHash = (Get-FileHash -LiteralPath "$app\Entryleaf.dll").Hash
    $logPath = Join-Path $root "interrupt-$Round.log"
    if (Test-Path -LiteralPath $logPath) { throw 'Interruption log already exists' }
    $argsForSetup = @('/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', '/NORESTART',
        '/NOICONS', '/NOCLOSEAPPLICATIONS', '/NORESTARTAPPLICATIONS', "/DIR=""$target""", "/LOG=""$logPath""")
    $before = @(Get-ChildItem -LiteralPath $target -File -Force -Filter 'is-*.tmp' | ForEach-Object FullName)
    $started = [datetime]::UtcNow
    $parent = Start-Process -FilePath "$root\$name.exe" -ArgumentList $argsForSetup -WindowStyle Hidden -PassThru
    if (!$parent) { throw 'No process returned for the test installer' }
    $child = $null
    $stage = 'identify installer worker'
    try {
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $reportedMissingPath = $false
        while (!$parent.HasExited -and [datetime]::UtcNow -lt $deadline) {
            $workers = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($parent.Id)" |
                Where-Object { $_.Name -in "$name.tmp", 'setup.tmp' })
            if ($workers.Count -eq 1) {
                $worker = $workers[0]
                # A newly observed CIM row can have no executable path yet.
                # Re-query the parent. Never act on a PID from an incomplete row.
                if ([string]::IsNullOrWhiteSpace($worker.ExecutablePath)) {
                    if (!$reportedMissingPath) { Write-Host 'Waiting for installer worker path' }
                    $reportedMissingPath = $true
                    Start-Sleep -Milliseconds 25
                    continue
                }
                if (!$worker.ExecutablePath.StartsWith("$env:TEMP\is-", [StringComparison]::OrdinalIgnoreCase)) {
                    throw 'Unexpected installer worker directory'
                }
                $child = [Diagnostics.Process]::GetProcessById($worker.ProcessId)
                $null = $child.Handle
                $parentStart = $parent.StartTime
                if (!$parentStart -or $worker.ExecutablePath -ine $child.MainModule.FileName -or
                    $parent.SessionId -ne $child.SessionId -or $child.StartTime -lt $parentStart.AddSeconds(-1)) {
                    throw 'Unexpected installer worker'
                }
                break
            }
            Start-Sleep -Milliseconds 25
        }
        if (!$child) { throw 'Cannot identify the installer worker' }
        $stage = 'wait for assembly replacement'
        while (!$child.HasExited -and !$parent.HasExited -and [datetime]::UtcNow -lt $deadline) {
            if (Test-AssemblyRecorded $logPath "$target\Entryleaf.dll") {
                $stage = 'interrupt verified installer'
                if ($DelayMs) { Start-Sleep -Milliseconds $DelayMs }
                $child.Kill()
                if (!$child.WaitForExit(20000) -or !$parent.WaitForExit(30000) -or
                    (Test-Path -LiteralPath "$target\Entryleaf.exe")) { throw 'An interrupted installation is launchable' }
                # The log is a timing signal only. Independently require the
                # intended new bytes on disk after both processes have exited.
                $stage = 'verify interrupted assembly'
                if ((Get-FileHash -LiteralPath "$target\Entryleaf.dll").Hash -cne $nextHash) {
                    throw 'Interrupted installation does not contain the new assembly'
                }
                $stage = 'record interrupted writes'
                Record-InterruptedWrites $before $logPath $started ([datetime]::UtcNow)
                Write-Host 'PASS | interrupted during replacement, launcher withheld'
                return
            }
            Start-Sleep -Milliseconds 10
        }
        if ((Test-Path -LiteralPath $logPath) -and
            (Select-String -LiteralPath $logPath -SimpleMatch 'Upgrade stopped before replacing files:' -Quiet)) {
            throw 'Installer stopped during exclusive preflight before the interruption point'
        }
        throw 'Missed the installer interruption point'
    } catch {
        Write-Host "Interruption $Round failed at '$stage', line $($_.InvocationInfo.ScriptLineNumber)"
        throw
    } finally {
        if ($child) { $child.Dispose() }
        $parent.Dispose()
    }
}

function Assert-InstalledPayload([string]$Source, [string]$Step, [string]$SymbolsHash) {
    $expected = @(Get-ChildItem -LiteralPath $Source -File -Recurse -Force | Where-Object Extension -ne '.pdb')
    foreach ($file in $expected) {
        $relative = [IO.Path]::GetRelativePath($Source, $file.FullName)
        $installed = Join-Path $target $relative
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -cne (Get-FileHash -LiteralPath $installed).Hash) {
            throw "Unexpected $relative after $Step"
        }
    }
    $files = @(Get-ChildItem -LiteralPath $target -Recurse -File -Force)
    if ($Hosted) {
        foreach ($path in $fragments.Keys) {
            $fragment = Get-Item -LiteralPath $path -Force
            if ($fragment.LinkType -or ($fragment.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Get-FileHash -LiteralPath $path).Hash -cne $fragments[$path]) {
                throw "Interrupted write changed after $Step"
            }
        }
        $files = @($files | Where-Object {
            !$fragments.ContainsKey($_.FullName) -and
                !($_.DirectoryName -eq $target -and $_.Name -match '^unins\d+\.(exe|dat|msg)$')
        })
    }
    if ($SymbolsHash) {
        if ((Get-FileHash -LiteralPath $symbols).Hash -cne $SymbolsHash) { throw "Unexpected symbols after $Step" }
        $files = @($files | Where-Object FullName -ne $symbols)
    }
    if ($files.Count -ne $expected.Count) {
        $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($sourceFile in $expected) {
            $null = $paths.Add([IO.Path]::GetRelativePath($Source, $sourceFile.FullName))
        }
        foreach ($actual in $files) {
            if (!$paths.Contains([IO.Path]::GetRelativePath($target, $actual.FullName))) {
                Write-SetupFileSummary $actual "after $Step"
            }
        }
        throw "Unexpected files after $Step (expected $($expected.Count), found $($files.Count))"
    }
    foreach ($test in '--check-release-files','--check-personal-vault') {
        $appHost = Start-Process -FilePath "$target\Entryleaf.exe" -ArgumentList $test -WindowStyle Hidden -PassThru
        try {
            if (!$appHost.WaitForExit(120000)) {
                $appHost.Kill()
                throw "Installed application timed out during $test after $Step"
            }
            if ($appHost.ExitCode -isnot [int] -or $appHost.ExitCode -ne 0) {
                throw "Installed application failed or returned no exit code during $test after $Step"
            }
        } finally { $appHost.Dispose() }
    }
    Assert-InstallerFixture $Step
    Write-Host "PASS | $Step ($($expected.Count) files verified)"
}

if ($Hosted) { Test-PreallocationCheck }
Invoke-InstallerCheck $old 'install'
if ($Hosted) {
    dotnet $probe installer-fixture prepare $fixture
    if ($LASTEXITCODE) { throw 'Could not create the disposable installer fixture' }
    foreach ($name in 'personal.vault',"installer-$fixture.elbackup") {
        $path = Join-Path $userData $name
        $original[$path] = (Get-FileHash -LiteralPath $path).Hash
    }
}
Assert-InstalledPayload $previous 'install'
# Recreate the former installer layout. A failed upgrade must preserve all old
# bytes even when the locked file is late in the installation order.
$symbols = Join-Path $target 'Entryleaf.pdb'
[IO.File]::Copy((Join-Path $previous 'Entryleaf.pdb'), $symbols)
$symbolHash = (Get-FileHash -LiteralPath $symbols).Hash
foreach ($relative in 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe','zh-Hant\PresentationCore.resources.dll') {
    $held = [IO.File]::Open((Join-Path $target $relative), 'Open', 'Read', 'None')
    try { Invoke-InstallerCheck $new "locked-$([IO.Path]::GetFileName($relative))" $relative }
    finally { $held.Dispose() }
    Assert-InstalledPayload $previous "failed upgrade ($relative)" $symbolHash
}
# Repeat the original timing before sampling later writes on disposable PR runners.
# Verify every round independently. A later success cannot hide an earlier failure.
$delays = @(0)
if ($Hosted -and $env:GITHUB_EVENT_NAME -eq 'pull_request') { $delays = @(0, 0, 0, 1, 4, 12) }
$round = 0
foreach ($delay in $delays) {
    $round++
    $suffix = if ($round -eq 1) { '' } else { "-$round" }
    if ($Hosted) {
        Write-Host "Upgrade interruption round $round of $($delays.Count), requested delay $delay ms"
        # Same temporary naming convention, same executable prefix, different content.
        $unrelated = Join-Path $target 'is-QA12345678.tmp'
        $copy = [IO.File]::ReadAllBytes("$target\unins000.exe")
        $copy[-1] = $copy[-1] -bxor 1
        $stream = [IO.File]::Open($unrelated, 'CreateNew', 'Write', 'None')
        try { $stream.Write($copy) } finally { $stream.Dispose() }
        $unchanged = (Get-FileHash -LiteralPath $unrelated).Hash
        Stop-TestUpgrade $round $delay
        Assert-InstallerFixture "interrupted replacement$suffix"
    }
    Invoke-InstallerCheck $new "upgrade$suffix"
    if ($Hosted) {
        if ((Get-FileHash -LiteralPath $unrelated).Hash -cne $unchanged) { throw 'Unrelated temporary file changed' }
        [IO.File]::Delete($unrelated)
    }
    Assert-InstalledPayload $app "upgrade$suffix"
    Invoke-InstallerCheck $old "rollback$suffix"
    Assert-InstalledPayload $previous "rollback$suffix"
}
Invoke-InstallerCheck $bad 'mismatched-launcher'
Assert-InstallerFixture 'launcher rejected'
Invoke-InstallerCheck $old 'repair'
Assert-InstalledPayload $previous 'repair'
foreach ($fault in $launcherFailures.Keys) {
    Invoke-InstallerCheck $badFinal "launcher-$fault" -Fault $fault
    Assert-InstallerFixture "launcher failure ($fault)"
    # Reinstall the same build. Only byte-identical temporary files may be retired.
    Invoke-InstallerCheck $new "repair-$fault"
    Assert-InstalledPayload $app "repair after launcher failure ($fault)"
}
# A changed PDB can retain the same CodeView ID. Never remove it just because its name matches.
$altered = [IO.File]::ReadAllBytes((Join-Path $previous 'Entryleaf.pdb'))
$altered[-1] = $altered[-1] -bxor 1
[IO.File]::WriteAllBytes($symbols, $altered)
$alteredHash = (Get-FileHash -LiteralPath $symbols).Hash
Invoke-InstallerCheck $new 'preserve-unrelated'
Assert-InstalledPayload $app 'preserve unrelated file' $alteredHash
[IO.File]::Delete($symbols)
if ($Hosted) {
    $uninstaller = Join-Path $target 'unins000.exe'
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -isnot [int] -or $process.ExitCode -ne 0 -or
        (Test-Path -LiteralPath "$target\Entryleaf.exe")) { throw 'Uninstall failed' }
    Assert-InstallerFixture 'uninstall'
    Write-Host 'PASS | uninstall'

    # Reuse the disposable profile. Replace just the test installation's launcher
    # with an unrelated same-size inert fixture. Nothing executes this fixture.
    Invoke-InstallerCheck $new 'reinstall'
    Assert-InstalledPayload $app 'reinstall'
    $launcher = Get-Item -LiteralPath "$target\Entryleaf.exe"
    if ($launcher.DirectoryName -cne $target -or $launcher.Attributes -band [IO.FileAttributes]::ReparsePoint -or
        (Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        $launcher.Length -lt 1024 -or $launcher.Length -gt 16MB) { throw 'Unexpected test launcher' }
    $inert = Join-Path $root 'unrelated.bin'
    [IO.File]::WriteAllBytes($inert, [byte[]]::new($launcher.Length))
    $expectedHash = (Get-FileHash -LiteralPath $inert).Hash
    if ((Get-FileHash -LiteralPath $launcher.FullName).Hash -ceq $expectedHash) { throw 'Fixture equals launcher' }
    [IO.File]::Replace($inert, $launcher.FullName, (Join-Path $root 'original-apphost.bin'))
    $process = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -isnot [int] -or $process.ExitCode -ne 0 -or
        (Test-Path -LiteralPath "$target\Entryleaf.dll") -or
        (Get-FileHash -LiteralPath $launcher.FullName).Hash -cne $expectedHash) { throw 'Uninstall changed the unrelated file or did not finish' }
    Assert-InstallerFixture 'uninstall preserving unrelated launcher'
    Write-Host 'PASS | uninstall preserved unrelated same-size launcher replacement'
}
