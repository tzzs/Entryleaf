#Requires -Version 7.4
# Independent reader check. Use the same pwsh environment as check.ps1 after a normal release build.
# No external input paths, vault keys or credentials. Only a new directory and public fixture IDs.
[CmdletBinding()]
param([switch]$Prepare)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell on Windows' }
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
Set-Location -LiteralPath $project
function Assert-LocalItem([string]$relative) {
    $full = $project
    foreach ($part in $relative.Split('\')) {
        if (!$part -or $part -in '.','..') { throw 'Path' }
        $full = Join-Path $full $part
        $item = Get-Item -LiteralPath $full -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Link' }
    }
    return $full
}
$archiveHash = '49B008E4CA9E9DB9CB22E1173EC0F7676235B5309D7B47213CF81010CD1BBEED'
if ($Prepare) {
    $base=Assert-LocalItem 'obj'
    $destination=Join-Path $base 'keeper-check'
    if (!(Test-Path -LiteralPath $destination)) { New-Item -ItemType Directory -Path $destination | Out-Null }
    $destination=Assert-LocalItem 'obj\keeper-check'
    $package=Join-Path $destination 'KeePass-2.62.zip'
    if (!(Test-Path -LiteralPath $package)) {
        $client=[Net.Http.HttpClient]::new()
        $client.MaxResponseContentBufferSize=4096000
        $client.Timeout=[TimeSpan]::FromSeconds(60)
        try {
            $url='https://sourceforge.net/projects/keepass/files/KeePass%202.x/2.62/KeePass-2.62.zip/download'
            $download=$client.GetByteArrayAsync($url).GetAwaiter().GetResult()
        } finally { $client.Dispose() }
        if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($download)) -cne $archiveHash) {throw 'Download digest'}
        $out=[IO.File]::Open($package,'CreateNew','Write','None')
        try { $out.Write($download) } finally { $out.Dispose() }
    }
    $package=Assert-LocalItem 'obj\keeper-check\KeePass-2.62.zip'
    $image=Join-Path $destination 'KeePass.exe'
    if (!(Test-Path -LiteralPath $image)) {
        $bytes=[IO.File]::ReadAllBytes($package)
        if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -cne $archiveHash) {throw 'Package digest'}
        $zipStream=[IO.MemoryStream]::new($bytes,$false)
        $file=[IO.Compression.ZipArchive]::new($zipStream)
        try {
            $entry=$file.GetEntry('KeePass.exe')
            if (!$entry -or $entry.Length -ne 3271000) { throw 'Package entry' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$image,$false)
        } finally { $file.Dispose(); $zipStream.Dispose() }
    }
}
$assemblyFile = Assert-LocalItem 'obj\keeper-check\KeePass.exe'
$zip = Assert-LocalItem 'obj\keeper-check\KeePass-2.62.zip'
$vault = Assert-LocalItem 'bin\Release\Kdbx\net10.0-windows\Entryleaf.Vault.exe'
$digest = Assert-LocalItem 'obj\kdbx-check\VaultDigest.g.cs'
$preview = Assert-LocalItem 'preview\desktop'
if ((Get-FileHash -LiteralPath $zip).Hash -cne $archiveHash) {throw 'Package digest'}
$libraryHash = 'AFB89B74AE1B8519F483D600095F4DF8D86628178AF6ACDC5F2B23888C89C3F3'
$libraryBytes = [IO.File]::ReadAllBytes($assemblyFile)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    if ([BitConverter]::ToString($sha.ComputeHash($libraryBytes)).Replace('-','') -ne $libraryHash) { throw 'Assembly digest' }
} finally { $sha.Dispose() }
$signature = Get-AuthenticodeSignature -LiteralPath $assemblyFile
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne '7D31591AF4F25C5C1869BA51A9BA22286D422870') {throw 'Signing certificate'}
$hash = (Get-FileHash -LiteralPath $vault).Hash
if (![IO.File]::ReadAllText($digest).Contains('SHA256="'+$hash+'"')) {throw 'Release build mismatch'}
$run = [guid]::NewGuid().ToString('N')
$dir = New-Item -ItemType Directory -Path (Join-Path $project "obj\keeper-check\run-$run")
if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Work directory'}
$env:TEMP=$env:TMP=$dir.FullName
$env:GOTRACEBACK='none'
$env:GODEBUG=''
$record = Join-Path $preview "interop-$run.txt"
$writer = [IO.StreamWriter]::new([IO.File]::Open($record,'CreateNew','Write','Read'))
function Write-Check([string]$item) { $writer.WriteLine($item); $writer.Flush(); Write-Host $item }
function Invoke-Fixture([string[]]$command, [string]$expected) {
    $reply = & $vault @command
    if ($LASTEXITCODE -ne 0 -or $reply -cnotmatch '^OK ([0-9]+) ([0-9a-f]{64})( [0-9]+)?$' -or
        ($Matches[1]+$Matches[3]) -cne $expected) { throw 'Fixture command' }
    return $Matches[2]
}
function Read-Generated([string]$file, [string]$revision) {
    if ($file -notin 'demo.kdbx','backup.kdbx') {throw 'Not generated'}
    $generated = Assert-LocalItem "obj\keeper-check\run-$run\$file"
    $bytes = [IO.File]::ReadAllBytes($generated)
    if ($bytes.Length -lt 512 -or $bytes.Length -gt 65536) { throw 'Fixture size' }
    $localSha = [Security.Cryptography.SHA256]::Create()
    try {
        if ([BitConverter]::ToString($localSha.ComputeHash($bytes)).Replace('-','') -ne $revision) {throw 'Fixture changed'}
    } finally { $localSha.Dispose() }
    return ,$bytes
}
function Test-IndependentReader([byte[]]$bytes, [byte]$mode) {
    if ($bytes.Length -lt 512 -or $bytes.Length -gt 65536 -or $mode -gt 3) { throw 'Test data' }
    $start = [Diagnostics.ProcessStartInfo]::new($reader)
    $start.WorkingDirectory = $dir.FullName
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.CreateNoWindow = $true
    $proc=[Diagnostics.Process]::Start($start)
    try {
        $stream = [IO.BinaryWriter]::new($proc.StandardInput.BaseStream)
        try {
            $stream.Write([byte]$mode)
            $stream.Write([int]$bytes.Length)
            $stream.Write($bytes)
        } finally { $stream.Dispose() }
        if (!$proc.WaitForExit(20000)) { $proc.Kill(); throw 'Check timeout' }
        if ($proc.ExitCode -ne 0) { Write-Check ('Reader result '+$proc.ExitCode); throw 'Independent reader failed' }
    } finally { $proc.Dispose() }
}
$stage='assembly'
Push-Location -LiteralPath $dir.FullName
try {
    if ((Get-Item -LiteralPath $assemblyFile).VersionInfo.FileVersion -ne '2.62.0.0') {throw 'Version'}
    $reader = Join-Path $dir.FullName 'ReadGenerated.exe'
    $privateImage = Join-Path $dir.FullName 'KeePass.exe'
    $stream = [IO.File]::Open($privateImage,'CreateNew','Write','None')
    try { $stream.Write($libraryBytes) } finally { $stream.Dispose() }
    $code = Assert-LocalItem 'test\kdbx\KeePassInterop.cs'
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /noconfig /define:KEEPASS_INTEROP /target:exe /platform:x64 /optimize+ /reference:System.dll /reference:System.Core.dll "/reference:$privateImage" "/out:$reader" $code
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $privateImage).Hash -ne $libraryHash) { throw 'Reader build' }
    Write-Check 'PASS | KeePass 2.62 | portable archive + managed image SHA256 + Authenticode | .NET Framework'
    $stage='generate'
    $empty = Invoke-Fixture @('create','A') '0'
    $stored = Invoke-Fixture @('save','A','2305',$empty) '2305'
    $current = Invoke-Fixture @('pin','A','256',$stored) '2305 256'
    $backup = Invoke-Fixture @('backup','A','2305',$current,'-') '2305 256'
    if ($current -cne $backup) {throw 'Backup mismatch'}
    $original = Read-Generated 'demo.kdbx' $current
    $stage='open'
    Test-IndependentReader $original 0
    Write-Check 'PASS | independent reader | 3 sites, exact fixtures, protected passwords, 1 favorite'
    $stage='backup'
    Test-IndependentReader (Read-Generated 'backup.kdbx' $backup) 0
    Write-Check 'PASS | backup opened independently'
    $stage='wrong key'
    Test-IndependentReader $original 1
    Write-Check 'PASS | wrong test key rejected'
    $stage='changed payload'
    Test-IndependentReader $original 2
    Write-Check 'PASS | changed payload rejected'
    $stage='truncated'
    Test-IndependentReader $original 3
    Write-Check 'PASS | truncated payload rejected'
    $stage='restore'
    $newer = Invoke-Fixture @('save','A','2307',$current) '2307 256'
    $restored = Invoke-Fixture @('restore','A','2307',$newer,$backup) '2305 256'
    if ($current -cne $restored) {throw 'Revision mismatch'}
    Test-IndependentReader (Read-Generated 'demo.kdbx' $restored) 0
    Write-Check 'PASS | restore after edit | same encrypted revision | independent reader'
    Write-Check 'Only freshly generated test files, no general importer or vault UI'
} catch {
    Write-Check ('FAIL | '+$stage+' | '+$_.Exception.GetBaseException().GetType().FullName+' | line '+$_.InvocationInfo.ScriptLineNumber)
    exit 1
} finally {
    Pop-Location
    $writer.Dispose()
    Write-Host $record
}
