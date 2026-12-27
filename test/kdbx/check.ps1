# Run in a fresh PowerShell process. Only -Prepare enables downloading.
param([switch]$Prepare,[switch]$BuildVault,[switch]$UseSignedVault)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location -LiteralPath $project
if (!(Test-Path -LiteralPath 'Entryleaf.csproj')) {throw 'Missing project'}
if (!(Test-Path -LiteralPath 'obj')) { New-Item -Type Directory -Path 'obj' | Out-Null }
if ((Get-Item -LiteralPath 'obj').Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'No linked cache'}
$base=Join-Path $PWD 'obj\kdbx-check'
$archive=Join-Path $base 'go1.26.12.windows-amd64.zip'
$sum='9c7ccefaccc9865cc5493fb02f6eddc053d45acbc6e86f30ab6c400613d7fcf4'
if (!(Test-Path -LiteralPath $base)) {New-Item -Type Directory -Path $base | Out-Null}
if ((Get-Item -LiteralPath $base).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Link not allowed'}
if (!(Test-Path -LiteralPath $archive)) {
    if (!$Prepare) { throw 'First run requires -Prepare' }
    Invoke-WebRequest -UseBasicParsing -Uri 'https://dl.google.com/go/go1.26.12.windows-amd64.zip' -OutFile $archive -TimeoutSec 150
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sum) {throw 'Go archive hash mismatch'}
'Go toolchain SHA256 PASS'
if (!(Test-Path -LiteralPath (Join-Path $base 'go'))) {
    if (!$Prepare) { throw 'First run requires -Prepare' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$base)
}

$env:GOROOT=Join-Path $base 'go'
$go=Join-Path $env:GOROOT 'bin\go.exe'
$env:GOPATH=Join-Path $base 'packages'
$env:GOMODCACHE=Join-Path $base 'packages\pkg\mod'
$env:GOCACHE=Join-Path $base 'build'
$env:GOTMPDIR=Join-Path $base 'temp'
$env:TEMP=$env:TMP=$env:GOTMPDIR
$env:APPDATA=Join-Path $base 'settings'
$env:LOCALAPPDATA=$env:APPDATA
$env:GOFLAGS=''
$env:GOENV='off'
$env:GOWORK='off'
$env:GOTOOLCHAIN='local'
$env:CGO_ENABLED='0'
$env:GOPROXY='https://proxy.golang.org'
$env:GOSUMDB='sum.golang.org'
$env:GOPRIVATE=$env:GONOSUMDB=$env:GONOPROXY=''
if (!(Test-Path -LiteralPath $env:GOTMPDIR)) { New-Item -Type Directory -Path $env:GOTMPDIR | Out-Null }
Set-Location -LiteralPath test\kdbx

if ((& $go version) -ne 'go version go1.26.12 windows/amd64') {throw 'Wrong toolchain'}
$before=(Get-FileHash -LiteralPath go.sum).Hash
if ($Prepare) {
    & $go mod download github.com/tobischo/gokeepasslib/v3 github.com/tobischo/argon2 golang.org/x/crypto golang.org/x/sys
    if ($LASTEXITCODE -ne 0) {throw 'Module download failed'}
}
$env:GOPROXY='off'
& $go mod verify
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath go.sum).Hash -ne $before) {throw 'Dependency mismatch'}
if ($BuildVault) {
    $helper = Join-Path $base 'Entryleaf.Vault.exe'
    if ($UseSignedVault) {
        # Embed the final signed bytes. Rebuilding the helper here would invalidate its signature.
        & "$project\.github\release\verify-signature.ps1" -Path $helper
    } else {
        & $go build -mod=readonly -buildvcs=false -trimpath -o $helper ./cmd/demovault
        if ($LASTEXITCODE -ne 0) {throw 'Demo backend build failed'}
    }
    $hash=(Get-FileHash -LiteralPath $helper -Algorithm SHA256).Hash
    $type='namespace Entryleaf; internal static class BuiltVault { internal const string SHA256="'+$hash+'"; }'
    $digest = Join-Path $base 'VaultDigest.g.cs'
    if (!(Test-Path -LiteralPath $digest) -or (Get-Content -LiteralPath $digest -Raw) -cne $type) {
        Set-Content -LiteralPath $digest -Value $type -Encoding ascii -NoNewline
    }
} else {
    & $go test -mod=readonly -buildvcs=false -trimpath -count=1 -timeout=90s -v ./...
}
if ($LASTEXITCODE -ne 0) {throw 'KDBX tests failed'}
if ((Get-FileHash -LiteralPath go.sum).Hash -ne $before) {throw 'Dependency lock changed'}
