# Run from a reviewed checkout, with the expected publisher set independently of the download.
#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Assets,
    [Parameter(Mandatory)][string]$Catalog,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?(?:\+[A-Za-z0-9.-]+)?\z')][string]$Version,
    [ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$ExpectedCatalogSha256
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows trust verification is required' }
$dir = Get-Item -LiteralPath $Assets -Force
$cat = Get-Item -LiteralPath $Catalog -Force
if ($dir.PSProvider.Name -ne 'FileSystem' -or !$dir.PSIsContainer -or
    $cat.PSProvider.Name -ne 'FileSystem' -or $cat.PSIsContainer -or $cat.Name -cne 'Entryleaf.cat' -or
    ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    ($cat.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected asset or catalog path' }
$installer = "Entryleaf-$Version-win-x64-setup.exe"
$portable = "Entryleaf-$Version-win-x64-portable.zip"
$names = @($installer, $portable, 'Entryleaf.cdx.json', 'SHA256SUMS.txt')
$files = @(Get-ChildItem -LiteralPath $dir.FullName -Force)
if ($files.Count -ne $names.Count) { throw 'Expected precisely four release assets beside the separate catalog' }
$locks = [Collections.Generic.List[IO.FileStream]]::new()
try {
    foreach ($file in $files) {
        if ($file.PSIsContainer -or $file.Name -cnotin $names -or $file.Length -le 0 -or
            $file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected release item' }
        $locks.Add([IO.File]::OpenRead($file.FullName))
    }
    $locks.Add([IO.File]::OpenRead($cat.FullName))
    $catalogHash = (Get-FileHash -LiteralPath $cat.FullName).Hash
    if ($ExpectedCatalogSha256 -and $catalogHash -ine $ExpectedCatalogSha256) { throw 'Catalog digest mismatch' }
    $verify = Join-Path $PSScriptRoot 'verify-signature.ps1'
    & $verify -Path $cat.FullName
    if ((Test-FileCatalog -Path $dir.FullName -CatalogFilePath $cat.FullName) -ne 'Valid') {
        throw 'Release assets differ from signed catalog'
    }
    $base = $dir.FullName
    & $verify -Path (Join-Path $base $installer)
    $sums = @(Get-Content -LiteralPath (Join-Path $base 'SHA256SUMS.txt') -Encoding utf8)
    if ($sums.Count -ne 3) { throw 'Expected three release checksums' }
    foreach ($name in $installer, $portable, 'Entryleaf.cdx.json') {
        $hash = (Get-FileHash -LiteralPath (Join-Path $base $name)).Hash.ToLowerInvariant()
        if ($sums -cnotcontains "$hash  $name") { throw "Checksum mismatch for $name" }
    }
    $zip = Join-Path $base $portable
    $sbom = Join-Path $base 'Entryleaf.cdx.json'
    $digest = & "$PSScriptRoot\check-archive.ps1" -Archive $zip -Sbom $sbom -Commit $Commit -Version $Version

    # No extraction paths are taken from the archive. Do not launch the downloaded program.
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $tmp = [IO.Directory]::CreateTempSubdirectory('Entryleaf-signatures-')
        try {
            foreach ($name in 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe') {
                $dest = Join-Path $tmp.FullName $name
                [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($name), $dest, $false)
                try { & $verify -Path $dest }
                finally { [IO.File]::Delete($dest) }
            }
        } finally { [IO.Directory]::Delete($tmp.FullName, $false) }
    } finally { $archive.Dispose() }
    Write-Host "Catalog SHA256 $catalogHash"
    Write-Host "Signed application SHA256 $digest"
    $digest
} finally {
    foreach ($lock in $locks) { $lock.Dispose() }
}
