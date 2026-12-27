# Online restore for the exact Windows build that CI and Release publish with --no-restore.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$audit = @(
    '--source', 'https://api.nuget.org/v3/index.json', '--source', (Resolve-Path .\obj\windows-sdk).Path
    '--configfile', '.\.github\nuget-audit.config', '--packages', '.\obj\local-packages', '--force'
    '-p:NuGetAudit=true', '-p:NuGetAuditMode=all', '-p:NuGetAuditLevel=low'
    '-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905'
)
dotnet restore Entryleaf.csproj -r win-x64 -p:Configuration=Release -p:SelfContained=true @audit
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$assets = Get-Content -LiteralPath .\obj\project.assets.json -Raw | ConvertFrom-Json -AsHashtable
foreach ($library in $assets.libraries.GetEnumerator()) {
    if ($library.Value.type -eq 'package') { Write-Output $library.Key }
}

# NuGet can record PackageDownload advisories without emitting NU190x diagnostics.
# Audit the exact SDK/runtime pack versions as PackageReferences in a restore-only
# project with its own assets file. Do not add references to the application.
$packs = $assets.project.frameworks.Values.downloadDependencies
if (!$packs) { throw 'No Windows publish packs found in project.assets.json' }
$project = [xml]'<Project Sdk="Microsoft.NET.Sdk"><ItemGroup /></Project>'
foreach ($pack in $packs) {
    Write-Output "$($pack.name) $($pack.version)"
    $reference = $project.CreateElement('PackageReference')
    $reference.SetAttribute('Include', $pack.name)
    $reference.SetAttribute('Version', $pack.version)
    $reference.SetAttribute('ExcludeAssets', 'all')
    $null = $project.SelectSingleNode('/Project/ItemGroup').AppendChild($reference)
}
$dir = New-Item -Type Directory -Path .\obj\pack-audit -Force
$path = Join-Path $dir.FullName 'Packs.csproj'
$project.Save($path)
$tfm = $assets.project.restore.originalTargetFrameworks[0]
dotnet restore $path "-p:TargetFramework=$tfm" -p:DisableImplicitFrameworkReferences=true `
    -p:RestoreEnablePackagePruning=false @audit
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& .\.github\release\verify-packs.ps1

# Incremental WPF builds can retain a generated type helper that a clean build omits.
# Clean the RID-specific output after restore so the reviewed digest is reproducible.
dotnet clean Entryleaf.csproj -c Release -r win-x64 -p:SelfContained=true --verbosity quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
