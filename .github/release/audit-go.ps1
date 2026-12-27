# Run in a separate pwsh process after publishing. Inventory the code linked into the demo helper.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath "$PSScriptRoot\..\.."
$exe = (Resolve-Path -LiteralPath '.\bin\publish\win-x64\Entryleaf.Vault.exe').Path
$env:GOROOT = (Resolve-Path -LiteralPath '.\obj\kdbx-check\go').Path
$env:Path = "$env:GOROOT\bin;$env:Path"
$go = "$env:GOROOT\bin\go.exe"
$env:GOPATH = Join-Path $PWD 'obj\govulncheck'
$env:GOMODCACHE = Join-Path $env:GOPATH 'pkg\mod'
$env:GOCACHE = Join-Path $env:GOPATH 'build'
$env:GOENV = $env:GOWORK = 'off'
$env:GOFLAGS = $env:GOPRIVATE = $env:GONOSUMDB = $env:GONOPROXY = ''
$env:CGO_ENABLED = '0'
$env:GOTOOLCHAIN = 'local'
$env:GOPROXY = 'https://proxy.golang.org'
$env:GOSUMDB = 'sum.golang.org'
$package = & $go mod download -json golang.org/x/vuln@v1.11.0 | ConvertFrom-Json
if ($LASTEXITCODE -or $package.Sum -cne 'h1:iRXbH7VKDQgmgSut6EX60AYCaBK9i5DWWe7jpwj7QWw=') {
    throw 'Unexpected govulncheck package'
}
& $go run golang.org/x/vuln/cmd/govulncheck@v1.11.0 -mode=binary $exe
if ($LASTEXITCODE) { throw 'Go vulnerability check failed' }
