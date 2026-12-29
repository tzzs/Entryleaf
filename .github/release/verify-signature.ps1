param([Parameter(Mandatory)][string[]]$Path)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:ENTRYLEAF_PUBLISHER)) { throw 'Missing approved publisher subject' }
foreach ($file in $Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode' -or
        $signature.SignerCertificate.Subject -cne $env:ENTRYLEAF_PUBLISHER -or !$signature.TimeStamperCertificate) {
        throw "Missing or untrusted publisher signature or timestamp on $file"
    }
    Write-Host "Verified $file"
}
