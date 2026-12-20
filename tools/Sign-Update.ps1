# Only sign bytes here. Package execution belongs in a separate step without signing secrets.
param(
    [Parameter(Mandatory)][string]$Version,
    [System.Security.Cryptography.RSA]$Key
)
$ErrorActionPreference = 'Stop'
$localKey = !$Key
try {
    if ($localKey) {
        if (!$env:TOWNPORTAL_SIGNING_KEY) { throw 'Missing release signing key.' }
        $Key = [Security.Cryptography.RSA]::Create()
        $read = 0
        $Key.ImportPkcs8PrivateKey([Convert]::FromBase64String($env:TOWNPORTAL_SIGNING_KEY), [ref]$read)
    }
    if ($Key.KeySize -lt 3072) { throw 'Use a 3072-bit or larger RSA signing key.' }
    $digest = (Get-FileHash dist/D3TownPortal.exe -Algorithm SHA256).Hash
    $bytes = (Get-Item dist/D3TownPortal.exe).Length
    $payload = [Text.Encoding]::UTF8.GetBytes("D3TownPortal/win-x64/v1|$Version|$bytes|$digest")
    $signature = $Key.SignData($payload, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)
    @{ Version = $Version; Bytes = $bytes; Hash = $digest; Signature = [Convert]::ToBase64String($signature) } |
        ConvertTo-Json | Set-Content dist/update.json -Encoding utf8NoBOM
}
finally { if ($localKey -and $Key) { $Key.Dispose() } }
