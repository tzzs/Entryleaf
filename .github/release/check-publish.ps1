[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(Mandatory,ParameterSetName='Approve')][switch]$RequireApproval,
    [Parameter(Mandatory,ParameterSetName='Rebuild')][switch]$VerifyRebuild,
    [Parameter(Mandatory,ParameterSetName='Compare')][string]$Directory,
    [Parameter(Mandatory,ParameterSetName='Compare')][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$ExpectedSha256
)
$ErrorActionPreference = 'Stop'
$compare = $PSCmdlet.ParameterSetName -eq 'Compare'
if (!$compare) { $Directory = "$PSScriptRoot\..\..\bin\publish\win-x64" }
$root = Get-Item -LiteralPath $Directory -Force
if ($root.PSProvider.Name -ne 'FileSystem' -or !$root.PSIsContainer -or
    ($root.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Expected a plain application directory' }
$dir = $root.FullName
$files = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($item in Get-ChildItem -LiteralPath $dir -Recurse -Force) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked publish input' }
    if ($item.PSIsContainer) { continue }
    if ($item.Extension -eq '.pdb') {
        if ($compare -or $VerifyRebuild -or $RequireApproval) { throw 'Debug symbol in packaged application' }
        continue
    }
    if ($item.Name -like 'Entryleaf.StorageChecks*' -or
        $item.Extension -in '.vault','.kdbx','.elbackup','.dpapi','.pending','.csv','.pfx','.key','.log','.tmp','.bak') {
        throw 'Unexpected private or temporary file in publish output'
    }
    $files.Add([IO.Path]::GetRelativePath($dir, $item.FullName).Replace('\','/'), (Get-FileHash -LiteralPath $item.FullName).Hash)
}
foreach ($name in 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe','LICENSE','NOTICE.md','NOTICE-MIT.txt','THIRD_PARTY_NOTICES.md',
    'licenses/Microsoft.NETCore.App.Runtime.win-x64-LICENSE.TXT','licenses/Microsoft.NETCore.App.Runtime.win-x64-THIRD-PARTY-NOTICES.TXT',
    'licenses/Microsoft.WindowsDesktop.App.Runtime.win-x64-LICENSE') {
    if (!$files.ContainsKey($name)) { throw "Missing $name" }
}
$lines = foreach ($file in $files.GetEnumerator()) { "$($file.Value)  $($file.Key)" }
$bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, [string[]]$lines))
$digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
if ($compare) {
    if ($digest -ine $ExpectedSha256) { throw 'Application differs from the expected file inventory' }
    Write-Host "Verified $($files.Count) application files. No code executed."
    return $digest
}
$app = [IO.File]::ReadAllBytes((Join-Path $dir 'Entryleaf.dll'))
if ([Text.Encoding]::ASCII.GetString($app).Contains('StorageCheckpoint') -or
    [Text.Encoding]::Unicode.GetString($app).Contains('SIMULATED_DISK_FULL')) {
    throw 'Storage fault injection present in app'
}
$manifest = "$PSScriptRoot\..\..\obj\reviewed-files.json"
if ($VerifyRebuild) {
    $reviewed = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
    if ($files.Count -ne $reviewed.Count) { throw 'File count changed during signing' }
    foreach ($file in $files.GetEnumerator()) {
        if (!$reviewed.ContainsKey($file.Key)) { throw 'Unexpected file during signing' }
        if ($file.Key -cin 'Entryleaf.exe','Entryleaf.dll','Entryleaf.Vault.exe') { continue }
        if ($reviewed[$file.Key] -ne $file.Value) { throw "Unexpected change to $($file.Key) during signing" }
    }
    Write-Host 'Verified contents of rebuilt payload'
    return
}
Write-Host "Unsigned payload SHA256 ($($files.Count) files): $digest"
if ($RequireApproval) {
    $commit = git rev-parse --verify HEAD
    if ($LASTEXITCODE -or $commit -cnotmatch '^[a-f0-9]{40}$' -or $commit -cne $env:REVIEWED_COMMIT -or
        $env:REVIEWED_PAYLOAD_SHA256 -ne $digest) {
        throw 'The reviewed source commit and independently reproduced payload must both match before signing.'
    }
    $helper = Get-FileHash -LiteralPath "$PSScriptRoot\..\..\obj\kdbx-check\Entryleaf.Vault.exe"
    if ($files['Entryleaf.Vault.exe'] -ne $helper.Hash) { throw 'Helper differs from reviewed payload' }
    $files | ConvertTo-Json | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
}
$digest
