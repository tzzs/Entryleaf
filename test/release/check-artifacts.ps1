# Exercise the actual unsigned package and small synthetic rejection cases.
#Requires -Version 7.4
param([Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$ExpectedSha256)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location -LiteralPath "$PSScriptRoot\..\.."
$scripts = (Resolve-Path -LiteralPath '.\.github\release').Path
$dir = (Resolve-Path -LiteralPath '.\bin\publish\win-x64').Path
$sbom = (Resolve-Path -LiteralPath '.\dist\Entryleaf.cdx.json').Path
$commit = git rev-parse --verify HEAD
$version = (Get-Content -LiteralPath .\package.json -Raw | ConvertFrom-Json).version
$checkDir = "$scripts\check-publish.ps1"
$checkZip = "$scripts\check-archive.ps1"
$verify = "$scripts\verify-distribution.ps1"
$null = & $checkDir -Directory $dir -ExpectedSha256 $ExpectedSha256
function Assert-Rejected([scriptblock]$Action, [string]$Reason) {
    try { $null = & $Action }
    catch {
        if (!$_.Exception.Message.Contains($Reason)) { throw }
        Write-Host "PASS | rejected $Reason"
        return
    }
    throw "Expected rejection for $Reason"
}

$tmp = [IO.Directory]::CreateTempSubdirectory('Entryleaf-inventory-').FullName
$assets = Join-Path $tmp 'assets'
$null = [IO.Directory]::CreateDirectory($assets)
$zip = Join-Path $assets "Entryleaf-$version-win-x64-portable.zip"
$setup = Join-Path $assets "Entryleaf-$version-win-x64-setup.exe"
$sums = Join-Path $assets 'SHA256SUMS.txt'
$bill = Join-Path $assets 'Entryleaf.cdx.json'
$cat = Join-Path $tmp 'Entryleaf.cat'
$small = Join-Path $tmp 'small.zip'
$probe = Join-Path $tmp 'probe'
$null = [IO.Directory]::CreateDirectory($probe)
$before = $env:ENTRYLEAF_PUBLISHER
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($dir, $zip, 'Fastest', $false)
    $digest = & $checkZip -Archive $zip -Sbom $sbom -Commit $commit -Version $version
    if ($digest -ine $ExpectedSha256) { throw 'Portable ZIP inventory differs from publish directory' }
    Write-Host "PASS | matching portable ZIP and inventory $digest"
    $bad = if ($commit[0] -eq '0') { '1' } else { '0' }
    $wrong = $bad + $commit.Substring(1)
    Assert-Rejected { & $checkZip -Archive $zip -Sbom $sbom -Version $version -Commit $wrong } 'Unexpected SBOM identity'
    Assert-Rejected { & $checkZip -Archive $zip -Sbom $sbom -Version "$version-test" -Commit $commit } 'Unexpected SBOM identity'

    foreach ($name in 'allow.pdb','transfer.csv','unexpected.txt') {
        $file = Join-Path $probe $name
        [IO.File]::WriteAllText($file, 'synthetic')
        try {
            $reason = switch ($name) {
                'allow.pdb' { 'Debug symbol' }
                'transfer.csv' { 'Unexpected private' }
                default { 'Missing Entryleaf.exe' }
            }
            Assert-Rejected { & $checkDir -Directory $probe -ExpectedSha256 $ExpectedSha256 } $reason
        } finally { [IO.File]::Delete($file) }
    }
    $badHash = if ($digest[0] -eq '0') { '1' } else { '0' }
    $badHash += $digest.Substring(1)
    Assert-Rejected { & $checkDir -Directory $dir -ExpectedSha256 $badHash } 'differs from the expected file inventory'

    $env:ENTRYLEAF_PUBLISHER = 'CN=Entryleaf synthetic untrusted publisher'
    [IO.File]::Copy($sbom, $bill)
    [IO.File]::Copy("$dir\Entryleaf.exe", $setup)
    $lines = foreach ($path in $zip,$bill,$setup) {
        "$((Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($path))"
    }
    $lines | Set-Content -LiteralPath $sums -Encoding utf8NoBOM
    $null = New-FileCatalog -Path $assets -CatalogFilePath $cat -CatalogVersion 2.0
    if ((Test-FileCatalog -Path $assets -CatalogFilePath $cat) -ne 'Valid') { throw 'Invalid catalog fixture' }
    Assert-Rejected { & $verify -Assets $assets -Catalog $cat -Version $version -Commit $commit } 'Missing or untrusted publisher'
    Assert-Rejected { & $verify -Assets $assets -Catalog $cat -Version $version -Commit $commit -ExpectedCatalogSha256 ('0'*64) } 'Catalog digest mismatch'
    [IO.File]::AppendAllText($sums, 'changed')
    if ((Test-FileCatalog -Path $assets -CatalogFilePath $cat) -eq 'Valid') { throw 'Changed catalog fixture accepted' }
    Write-Host 'PASS | changed catalog member rejected'

    $mini = Get-Content -LiteralPath $sbom -Raw | ConvertFrom-Json -AsHashtable
    $mini.components = @($mini.components | Where-Object { $_.type -eq 'file' -and $_.name -cin 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe' })
    if ($mini.components.Count -ne 3) { throw 'Expected three main binaries' }
    $mini | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $bill -Encoding utf8NoBOM
    foreach ($mode in 'changed','duplicate','unexpected','missing') {
        $handle = [IO.Compression.ZipFile]::Open($small, 'Create')
        try {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($handle, "$dir\Entryleaf.exe", 'Entryleaf.exe') | Out-Null
            if ($mode -ne 'missing') {
                $name = switch ($mode) {
                    'changed' { 'Entryleaf.dll' }
                    'duplicate' { 'Entryleaf.exe' }
                    'unexpected' { 'extra.dll' }
                }
                $null = $handle.CreateEntry($name)
            }
            $null = $handle.CreateEntry('Entryleaf.Vault.exe')
        } finally { $handle.Dispose() }
        try {
            $reason = switch ($mode) {
                'changed' { 'ZIP file differs from SBOM' }
                'missing' { 'Unexpected ZIP file count' }
                default { 'Unexpected, duplicate' }
            }
            Assert-Rejected { & $checkZip -Archive $small -Sbom $bill -Version $version -Commit $commit } $reason
        } finally { [IO.File]::Delete($small) }
    }
} finally {
    $env:ENTRYLEAF_PUBLISHER = $before
    foreach ($path in $small,$zip,$setup,$bill,$cat,$sums) { [IO.File]::Delete($path) }
    foreach ($folder in $probe,$assets,$tmp) { [IO.Directory]::Delete($folder, $false) }
}
