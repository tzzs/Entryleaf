# Inventory the dependencies recorded in the actual self-contained application and Go binary.
param([Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath "$PSScriptRoot\..\.."
$dir = (Resolve-Path '.\bin\publish\win-x64').Path
$deps = Get-Content "$dir\Entryleaf.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$packs = Get-Content '.\obj\pack-audit\obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
$assets = Get-Content '.\obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
$components = [Collections.Generic.List[object]]::new()
$version = $null
foreach ($entry in $deps.libraries.GetEnumerator()) {
    $id, $ver = $entry.Key -split '/', 2
    if ($entry.Value.type -eq 'project' -and $id -eq 'Entryleaf') { $version = $ver; continue }
    $id = $id -replace '^runtimepack\.',''
    $package = $packs.libraries["$id/$ver"] ?? $assets.libraries["$id/$ver"]
    if (!$package.sha512) { throw "Unresolved publish dependency $id/$ver" }
    $archive = Join-Path '.\obj\local-packages' "$id\$ver\$id.$ver.nupkg"
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash
    $license = switch ($id) {
        'Microsoft.NETCore.App.Runtime.win-x64' { @{id='MIT'} }
        'Microsoft.WindowsDesktop.App.Runtime.win-x64' { @{id='MIT'} }
        'Microsoft.Windows.SDK.NET.Ref' { @{name='Windows SDK';url='https://aka.ms/WinSDKLicenseURL'} }
        default { throw "Missing license review $id" }
    }
    $components.Add(@{type='library'; name=$id; version=$ver; purl="pkg:nuget/$id@$ver"
        licenses=@(@{license=$license});hashes=@(@{alg='SHA-512';content=$hash})})
}
if (!$version -or !$components.Count) { throw 'Incomplete runtime inventory' }

$go = & .\obj\kdbx-check\go\bin\go.exe version -m "$dir\Entryleaf.Vault.exe"
if ($LASTEXITCODE -or $go[0] -notmatch ':\s+go(\d+\.\d+\.\d+)$') { throw 'Missing Go build information' }
$goVersion = $Matches[1]
$notices = (Get-Content -LiteralPath "$dir\THIRD_PARTY_NOTICES.md" -Raw).Replace([string][char]13,'')
function Assert-Notice([string]$Heading, [string]$File) {
    $license = (Get-Content -LiteralPath $File -Raw).Replace([string][char]13,'').Trim()
    if (!$license -or !$notices.Contains("## $Heading" + [char]10 + [char]10 + $license)) {
        throw "Missing or outdated license text for $Heading"
    }
}
Assert-Notice "Go $goVersion" '.\obj\kdbx-check\go\LICENSE'
$components.Add(@{type='framework'; name='Go'; version=$goVersion; licenses=@(@{license=@{id='BSD-3-Clause'}})})
$sums = Get-Content '.\test\kdbx\go.sum'
$modules = 0
foreach ($line in $go) {
    if ($line -match '^\s+=>') { throw 'Unexpected Go module replacement' }
    if ($line -notmatch '^\s+dep\s+(\S+)\s+(\S+)\s+(\S+)$') { continue }
    $id, $ver, $sum = $Matches[1], $Matches[2], $Matches[3]
    if ($sums -cnotcontains "$id $ver $sum") { throw "Unpinned Go dependency $id" }
    $license = switch ($id) {
        'github.com/tobischo/gokeepasslib/v3' { 'MIT' }
        'github.com/tobischo/argon2' { 'BSD-3-Clause' }
        'golang.org/x/crypto' { 'BSD-3-Clause' }
        'golang.org/x/sys' { 'BSD-3-Clause' }
        default { throw "Missing Go license review $id" }
    }
    $file = if ($license -eq 'MIT') { 'LICENSE.md' } else { 'LICENSE' }
    Assert-Notice "$id@$ver" ".\obj\kdbx-check\packages\pkg\mod\$id@$ver\$file"
    $components.Add(@{type='library'; name=$id; version=$ver; purl="pkg:golang/$id@$ver"
        licenses=@(@{license=@{id=$license}});properties=@(@{name='go:sum';value=$sum})})
    $modules++
}
if (!$modules) { throw 'No Go modules found' }
foreach ($file in Get-ChildItem -LiteralPath $dir -Recurse -File | Sort-Object FullName) {
    if ($file.Extension -eq '.pdb') { continue }
    $components.Add(@{type='file'; name=[IO.Path]::GetRelativePath($dir,$file.FullName).Replace('\','/')
        hashes=@(@{alg='SHA-256';content=(Get-FileHash -LiteralPath $file.FullName).Hash})})
}
$bom = @{
    bomFormat='CycloneDX'; specVersion='1.6'; version=1
    metadata=@{component=@{type='application';name='Entryleaf';version=$version
        licenses=@(@{license=@{id='MIT'}})
        externalReferences=@(@{type='vcs';url="https://github.com/tzzs/Entryleaf/commit/$Commit"})}}
    components=$components
}
$null = New-Item -Type Directory -Path '.\dist' -Force
$bom | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath '.\dist\Entryleaf.cdx.json' -Encoding utf8NoBOM
Write-Host "CycloneDX 1.6: $($components.Count) components"
