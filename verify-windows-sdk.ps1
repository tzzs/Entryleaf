# Run only for an explicit first-time SDK cache setup. No installation or system changes.
param([switch]$Prepare)
Set-Location -LiteralPath $PSScriptRoot
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$pkg='microsoft.windows.sdk.net.ref.10.0.22000.57.nupkg'
$folder=Join-Path (Get-Location) 'obj\windows-sdk'
if(!(Test-Path -LiteralPath '.\obj')){ New-Item -Path '.\obj' -ItemType Directory | Out-Null }
if((Get-Item '.\obj').LinkType){throw 'Link'}
if(!(Test-Path -LiteralPath $folder)){New-Item -Path $folder -ItemType Directory | Out-Null}
if((Get-Item -LiteralPath $folder).LinkType){throw 'Link'}
$target=Join-Path $folder $pkg
if(!(Test-Path -LiteralPath $target)){
  if(!$Prepare){ throw 'Windows SDK pack missing. Use -Prepare for the initial Microsoft download.' }
  Invoke-WebRequest -Uri ('https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.net.ref/10.0.22000.57/'+$pkg) -OutFile $target -TimeoutSec 60
}
if((Get-Item -LiteralPath $target).LinkType){throw 'Link'}
if((Get-FileHash -LiteralPath $target -Algorithm SHA512).Hash -ne [Convert]::ToHexString([Convert]::FromBase64String('pRafUNY3UCHUl9AJjh5aDI2lD1jFv/6Ya0eGkO8FSZjYrt5sQ2lWCWO1/1zOsmqBiflu/xP1PLV9MCrcN+89cQ=='))){throw 'Hash mismatch'}
dotnet nuget verify $target --all --certificate-fingerprint 566A31882BE208BE4422F7CFD66ED09F5D4524A5994F50CCC8B05EC0528C1353
if($LASTEXITCODE -ne 0){throw 'Signature check failed'}
'Windows SDK package signature and pinned SHA-512 verified.'
