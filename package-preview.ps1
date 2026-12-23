#Requires -Version 7.4
# Package the already built Windows x64 preview. No download and no recursive source inclusion.
[CmdletBinding()]
param([switch]$VerifyOnly)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or ![Environment]::Is64BitProcess) {throw 'Use 64-bit PowerShell on Windows'}
Set-Location -LiteralPath $PSScriptRoot
function Get-LocalFile([string]$relative) {
    $path=$PSScriptRoot
    foreach($part in $relative.Split('\')) {
        if (!$part -or $part -in '.','..' -or $part.Contains(':') -or $part.Contains('/')) {throw 'Invalid path'}
        $path=Join-Path $path $part
        $item=Get-Item -LiteralPath $path -Force
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked files not allowed'}
    }
    if($item.PSIsContainer){throw 'Expected a file'}
    return $path
}
function Get-StreamDigest([IO.Stream]$stream) {
    try {return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}
    finally {$stream.Dispose()}
}
$version=([xml](Get-Content -LiteralPath (Get-LocalFile 'Entryleaf.csproj') -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if($version -cnotmatch '^\d+\.\d+\.\d+-preview\.\d+$'){throw 'Expected a preview version'}
$output='bin\Release\Kdbx\net10.0-windows'
$paths=[ordered]@{}
$expected=[ordered]@{}
foreach($name in @('Entryleaf.exe','Entryleaf.dll','Entryleaf.deps.json','Entryleaf.runtimeconfig.json',
        'Entryleaf.Vault.exe','Microsoft.Windows.SDK.NET.dll','WinRT.Runtime.dll',
        'LICENSE','NOTICE.md','NOTICE-MIT.txt','THIRD_PARTY_NOTICES.md','RELEASE-NOTES.md')) {
    $path=if ($name -eq 'RELEASE-NOTES.md') {Get-LocalFile $name} else {Get-LocalFile "$output\$name"}
    $paths[$name]=$path
    $expected[$name]=Get-StreamDigest ([IO.File]::OpenRead($path))
}
foreach ($key in 'Entryleaf.exe','Entryleaf.dll') {
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($paths[$key])
    if ($info.ProductName -cne 'Entryleaf' -or $info.ProductVersion -cne $version) {throw 'Rebuild the matching version'}
}
$launcher=[IO.File]::ReadAllBytes($paths['Entryleaf.exe'])
if([BitConverter]::ToUInt16($launcher, [BitConverter]::ToInt32($launcher,60)+4) -ne 0x8664){throw 'Expected x64 launcher'}
$assembly=[Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($paths['Entryleaf.dll']))
if($assembly -match 'VideoVerification|VideoProof|QqLogin|KeePassLib|TestReader|PartnerHarness' -or
    !$assembly.Contains('WindowsBrowserSources') -or !$assembly.Contains('VideoSuggestionSession')) {throw 'Wrong build configuration'}
$embedded=[Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($paths['Entryleaf.dll']))
if(!$embedded.Contains($expected['Entryleaf.Vault.exe'].ToUpperInvariant())) {throw 'Mismatched vault component'}
foreach($name in 'LICENSE','NOTICE.md','NOTICE-MIT.txt','THIRD_PARTY_NOTICES.md'){
    $source=if ($name -eq 'THIRD_PARTY_NOTICES.md') {"test\kdbx\$name"} else {$name}
    if($expected[$name] -cne (Get-StreamDigest ([IO.File]::OpenRead((Get-LocalFile $source))))){throw "Stale notice $name"}
}
# Confirm the two Windows runtime files against the pinned, original Microsoft package.
$pack=Get-LocalFile 'obj\windows-sdk\microsoft.windows.sdk.net.ref.10.0.22000.57.nupkg'
$pin='A5169F50D6375021D497D0098E1E5A0C8DA50F58C5BFFE986B478690EF054998D8AEDE6C4369560963B5FF5CCEB26A8189F96EFF13F53CB57D302ADC37EF3D71'
if ((Get-FileHash -Algorithm SHA512 -LiteralPath $pack).Hash -cne $pin){throw 'SDK cache mismatch'}
$sourceZip=[IO.Compression.ZipFile]::OpenRead($pack)
try {
    foreach($key in 'Microsoft.Windows.SDK.NET.dll','WinRT.Runtime.dll') {
        if((Get-StreamDigest ($sourceZip.GetEntry("lib/net8.0/$key").Open())) -cne $expected[$key]){throw 'SDK mismatch'}
    }
} finally { $sourceZip.Dispose() }
$dir=Join-Path $PSScriptRoot 'bin\packages'
if(!$VerifyOnly -and !(Test-Path -LiteralPath $dir)){New-Item -Path $dir -ItemType Directory | Out-Null}
if((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked package directory'}
$name="Entryleaf-$version-win-x64.zip"
$zip=Join-Path $dir $name
if (!$VerifyOnly) {
    if ((Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath "$zip.sha256")){throw 'Preview already exists. Use -VerifyOnly'}
    $archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($key in $paths.Keys) {
            $entry=$archive.CreateEntry("Entryleaf/$key",[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $inputFile=[IO.File]::OpenRead($paths[$key])
            try {
                $target=$entry.Open()
                try {$inputFile.CopyTo($target)} finally {$target.Dispose()}
            } finally {$inputFile.Dispose()}
        }
    } finally {$archive.Dispose()}
}
$artifact=Get-LocalFile "bin\packages\$name"
$archive=[IO.Compression.ZipFile]::OpenRead($artifact)
try {
    if ($archive.Entries.Count -ne $paths.Count) {throw 'Archive member count mismatch'}
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($entry in $archive.Entries) {
        if ($entry.FullName -cne ('Entryleaf/'+$entry.Name) -or $entry.Name -cnotin $paths.Keys -or
            !$seen.Add($entry.Name) -or $entry.Length -ne (Get-Item -LiteralPath $paths[$entry.Name]).Length -or
            (Get-StreamDigest ($entry.Open())) -cne $expected[$entry.Name]) {throw 'Archive integrity mismatch'}
    }
} finally {$archive.Dispose()}
$checksum=(Get-StreamDigest ([IO.File]::OpenRead($artifact)))+'  '+$name
if (!$VerifyOnly) {
    $sidecar=[IO.File]::Open("$zip.sha256",[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
    try {$sidecar.Write([Text.Encoding]::ASCII.GetBytes($checksum+[char]10))} finally {$sidecar.Dispose()}
}
if ([IO.File]::ReadAllText((Get-LocalFile "bin\packages\$name.sha256")) -cne ($checksum+[char]10)) {throw 'Checksum mismatch'}
"Verified $($paths.Count) entries | Win x64 | synthetic vault | SDK binaries | notices"
$checksum
