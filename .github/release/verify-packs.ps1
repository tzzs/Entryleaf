# Lock the signed archives themselves. The content hashes in project.assets.json
# are NuGet restore metadata, not necessarily hashes of the signed download.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath "$PSScriptRoot\..\.."
$approved = @{
    'Microsoft.NETCore.App.Runtime.win-x64/10.0.16' = 'gnVIqE78xDQTDYvgtPmXeD34YvMTOsNE31MFmnYTA3C+WtfW89ZOdaNaSsA44q5dKJwxEtxy1WKgVhJQmFxW9A=='
    'Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16' = 'ypeUolAcxuzC9byZ7Aq3u5/PkYAfKZmcF3s/6awb+D7n3mfPvsY5IZOonfGu83vSWNVHLrO1FbjwBOuST2cTHQ=='
    'Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16' = 'CMcHZJagMnY4EbghsW3GXoGj5NVbxqEpKARSWPXnFoyZAogGrHsTb0dJR6iwJEUkh02C5DqhqNu1rb1oZ565nw=='
    'Microsoft.Windows.SDK.NET.Ref/10.0.22000.57' = 'pRafUNY3UCHUl9AJjh5aDI2lD1jFv/6Ya0eGkO8FSZjYrt5sQ2lWCWO1/1zOsmqBiflu/xP1PLV9MCrcN+89cQ=='
}
$packs = Get-Content '.\obj\pack-audit\obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
if ($approved.Count -ne $packs.libraries.Count) { throw 'Unexpected number of Windows packs' }
$notices = New-Item -ItemType Directory -Force -Path .\obj\runtime-notices
foreach ($name in $packs.libraries.Keys) {
    if (!$approved.ContainsKey($name)) { throw "Unaudited pack $name" }
    $id, $version = $name.Split('/')
    $folder = Join-Path '.\obj\local-packages' $name
    $file = Join-Path $folder "$id.$version.nupkg"
    $expected = [Convert]::ToHexString([Convert]::FromBase64String($approved[$name]))
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA512).Hash -cne $expected) { throw "Changed pack $id" }
    $certificate = if ($id -eq 'Microsoft.Windows.SDK.NET.Ref') {
        '566A31882BE208BE4422F7CFD66ED09F5D4524A5994F50CCC8B05EC0528C1353'
    } else { '9A1B131BEE0605433056A4EA3815478A8E177961A968C6C0027C1093D1FEB630' }
    dotnet nuget verify $file --all --certificate-fingerprint $certificate | Out-Null
    if ($LASTEXITCODE) { throw "Unverified pack $id" }
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $file).Path)
    try {
        # NuGet may reuse an existing extraction. Check the actual bytes used by the SDK.
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -notmatch '^(data|runtimes|lib|ref|build|buildTransitive|analyzers)/.+[^/]$') { continue }
            $path = Join-Path $folder $entry.FullName
            $stream = $entry.Open()
            try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            if ((Get-FileHash -LiteralPath $path).Hash -cne $hash) { throw "Changed pack extraction $id" }
        }
        $files = switch ($id) {
            'Microsoft.NETCore.App.Runtime.win-x64' { 'LICENSE.TXT'; 'THIRD-PARTY-NOTICES.TXT' }
            'Microsoft.WindowsDesktop.App.Runtime.win-x64' { 'LICENSE' }
        }
        foreach ($entry in $files) {
            $notice = $archive.GetEntry($entry)
            if (!$notice) { throw "Missing notice for $id" }
            $destination = Join-Path $notices.FullName "$id-$entry"
            [IO.Compression.ZipFileExtensions]::ExtractToFile($notice, $destination, $true)
        }
        Write-Host "Verified pack signature, SHA-512 and extraction $name"
    } finally { $archive.Dispose() }
}
