# Run in a fresh clone using pwsh -NoProfile -File. Nothing is published or signed.
#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[a-fA-F0-9]{40}\z')][string]$Commit,
    [ValidatePattern('\A[a-fA-F0-9]{64}\z')][string]$ExpectedSha256,
    [string]$ToolchainArchives
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Use Windows x64 with a regular desktop account'
}
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
Set-Location -LiteralPath $root
function Assert-Source {
    $head = git rev-parse --verify HEAD
    if ($head -cne $Commit.ToLowerInvariant() -or (git status --porcelain --untracked-files=normal)) {
        throw 'A clean checkout of the exact requested commit is required'
    }
}
Assert-Source
# Ignored files in a reused checkout can also change MSBuild or the test results.
if (git ls-files --others --directory --no-empty-directory) { throw 'Use a new clone without ignored files' }
if (!(dotnet --list-sdks | Where-Object { $_ -match '^10\.0\.405 ' })) { throw 'Install .NET SDK 10.0.405' }
if ((node --version) -notmatch '^v(22|24)\.') { throw 'Use Node.js 22 or 24' }
if ($ToolchainArchives) {
    # Only copy the two original downloads. The preparation scripts check pinned
    # hashes before use. Never inherit an extracted toolchain or module cache.
    $archives = (Resolve-Path -LiteralPath $ToolchainArchives).Path
    foreach ($name in 'windows-sdk\microsoft.windows.sdk.net.ref.10.0.22000.57.nupkg',
                       'kdbx-check\go1.26.12.windows-amd64.zip') {
        $file = Get-Item -LiteralPath (Join-Path $archives $name) -Force
        if ($file.PSIsContainer -or $file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Expected an ordinary tool archive'
        }
        $dest = Join-Path "$root\obj" $name
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        [IO.File]::Copy($file.FullName, $dest, $false)
    }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_HTTP_CACHE_PATH = "$root\obj\audit-http"
$env:DOTNET_CLI_HOME = "$root\obj\cli-home"
$pin = '{"sdk":{"version":"10.0.405","rollForward":"disable"}}'
$pinPath = Join-Path $root 'global.json'
$stream = [IO.File]::Open($pinPath, 'CreateNew', 'Write', 'None')
try { $stream.Write([Text.Encoding]::UTF8.GetBytes($pin)) } finally { $stream.Dispose() }
try {
    if ((dotnet --version) -cne '10.0.405') { throw 'SDK selection failed' }
    pwsh -NoProfile -File .\verify-windows-sdk.ps1 -Prepare
    pwsh -NoProfile -File .\test\kdbx\check.ps1 -Prepare
    node fixtures.mjs
    node invalid-fixture.mjs
    node browser-fixtures.mjs
    node browser-fixtures.mjs --quoted
    node browser-fixtures.mjs --batch
    npm test
    pwsh -NoProfile -File .\test\release\check-storage.ps1
    pwsh -NoProfile -File .\restore-publish.ps1
    $app = "$root\bin\publish\win-x64"
    dotnet publish Entryleaf.csproj -c Release -r win-x64 --self-contained true --no-restore -p:UseSharedCompilation=false -p:CopyOutputSymbolsToPublishDirectory=false -o $app
    $digest = & "$PSScriptRoot\check-publish.ps1"
    if ($digest -cnotmatch '\A[A-F0-9]{64}\z') { throw 'No unambiguous payload digest' }
    if ($ExpectedSha256 -and $digest -ine $ExpectedSha256) { throw 'Independent build mismatch before tests' }
    pwsh -NoProfile -File "$PSScriptRoot\audit-go.ps1"
    foreach ($test in '--check-release-files','--check-personal-vault','--test-import','--check-browser-import') {
        dotnet "$app\Entryleaf.dll" $test
    }
    & "$PSScriptRoot\new-sbom.ps1" -Commit $Commit.ToLowerInvariant()
    pwsh -NoProfile -File .\test\release\check-artifacts.ps1 -ExpectedSha256 $digest
    $null = & "$PSScriptRoot\check-publish.ps1" -Directory $app -ExpectedSha256 $digest
} finally {
    if ([IO.File]::ReadAllText($pinPath) -ceq $pin) { [IO.File]::Delete($pinPath) }
}
Assert-Source
$record = [ordered]@{
    commit = $Commit.ToLowerInvariant()
    version = (Get-Content -LiteralPath .\dist\Entryleaf.cdx.json -Raw | ConvertFrom-Json).metadata.component.version
    unsignedPayloadSha256 = $digest
    fileCount = @(Get-ChildItem -LiteralPath $app -File -Recurse -Force).Count
    sdk = '10.0.405'
    signed = $false
}
$record | ConvertTo-Json | Set-Content -LiteralPath '.\dist\local-build.json' -Encoding utf8NoBOM
Write-Host "Local test build only. No review or release approval granted."
Write-Host "Source commit $Commit"
Write-Host "Unsigned payload SHA256 $digest"
Write-Host "Application directory $app"
