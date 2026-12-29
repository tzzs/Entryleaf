# Content check only. The signed-distribution entry point is verify-distribution.ps1.
#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$Sbom,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?(?:\+[A-Za-z0-9.-]+)?\z')][string]$Version
)
$ErrorActionPreference = 'Stop'
$zip = Get-Item -LiteralPath $Archive -Force
$bill = Get-Item -LiteralPath $Sbom -Force
foreach ($item in $zip, $bill) {
    if ($item.PSProvider.Name -ne 'FileSystem' -or $item.PSIsContainer -or $item.Length -eq 0 -or
        $item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Expected plain ZIP and SBOM files' }
}
if ($bill.Length -gt 8MB -or $zip.Length -gt 512MB) { throw 'Unexpected package size' }
$bom = Get-Content -LiteralPath $bill.FullName -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
$app = $bom.metadata.component
$vcs = @($app.externalReferences | Where-Object type -CEQ 'vcs')
if ($bom.bomFormat -cne 'CycloneDX' -or $bom.specVersion -cne '1.6' -or
    $app.type -cne 'application' -or $app.name -cne 'Entryleaf' -or $app.version -cne $Version -or
    $vcs.Count -ne 1 -or $vcs[0].url -cne "https://github.com/tzzs/Entryleaf/commit/$($Commit.ToLowerInvariant())") {
    throw 'Unexpected SBOM identity, version or source commit'
}
$expected = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
$names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($file in $bom.components | Where-Object type -CEQ 'file') {
    $name = $file.name
    if ($name -isnot [string] -or $name.Length -gt 240 -or
        $name -cnotmatch '\A[A-Za-z0-9_][A-Za-z0-9_+.-]*(?:/[A-Za-z0-9_][A-Za-z0-9_+.-]*)*\z' -or
        $name -match '\.(?:/|\z)|(?:\A|/)(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|/|\z)' -or
        !$names.Add($name)) { throw 'Invalid or duplicate SBOM file path' }
    if ($file.hashes.Count -ne 1 -or $file.hashes[0].alg -cne 'SHA-256' -or
        $file.hashes[0].content -isnot [string] -or $file.hashes[0].content -notmatch '\A[0-9A-Fa-f]{64}\z') {
        throw 'Missing or ambiguous SBOM file digest'
    }
    $expected.Add($name, $file.hashes[0].content.ToUpperInvariant())
}
foreach ($name in 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe') {
    if (!$expected.ContainsKey($name)) { throw "Missing SBOM entry for $name" }
}
$handle = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    if ($handle.Entries.Count -ne $expected.Count -or $expected.Count -gt 2048) { throw 'Unexpected ZIP file count' }
    $size = 0L
    foreach ($entry in $handle.Entries) {
        $name = $entry.FullName
        $size += $entry.Length
        if (!$expected.ContainsKey($name) -or !$names.Remove($name) -or $size -gt 1GB -or
            ($entry.ExternalAttributes -band 0x410) -or
            (($entry.ExternalAttributes -shr 16) -band 0xF000) -notin 0,0x8000) {
            throw 'Unexpected, duplicate, linked or oversized ZIP entry'
        }
        $stream = $entry.Open()
        try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($hash -cne $expected[$name]) { throw "ZIP file differs from SBOM for $name" }
    }
} finally { $handle.Dispose() }
if ($names.Count) { throw 'Incomplete ZIP inventory' }
$lines = foreach ($file in $expected.GetEnumerator()) { "$($file.Value)  $($file.Key)" }
$bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, [string[]]$lines))
Write-Host "Verified $($expected.Count) ZIP entries against the versioned SBOM without launching the application."
[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
