param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content dist/update.json -Raw | ConvertFrom-Json
if ($manifest.Version -cne $Version) { throw 'Release and manifest versions differ.' }
& ./dist/D3TownPortal.exe --verify-release | Out-Null
if ($LASTEXITCODE) { throw 'Update signature, version or package hash failed verification.' }
$lines = foreach ($file in 'D3TownPortal.exe', 'update.json') {
    $hash = (Get-FileHash "dist/$file" -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $file"
}
[IO.File]::WriteAllText((Join-Path $PWD "dist/SHA256SUMS"), ($lines -join "`n") + "`n", [Text.Encoding]::ASCII)
$lines
