# Run once before the first release: makes the update signing key and gives this
# repository's release workflow what it needs. The private key goes to KeyFile
# and to the release environment's secret, nowhere else. Back KeyFile up offline.
param(
    [Parameter(Mandatory)][string]$KeyFile,
    [string]$Repository = 'loremipsum1077/D3TownPortal',
    [string]$Feed = "https://github.com/$Repository/releases/latest/download/"
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Run this with PowerShell 7.' }
$KeyFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyFile)
$checkout = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)) + [IO.Path]::DirectorySeparatorChar
if ($KeyFile.StartsWith($checkout, [StringComparison]::OrdinalIgnoreCase)) { throw 'Keep the key outside this folder.' }
if (Test-Path -LiteralPath $KeyFile) { throw 'That file exists. An existing key is never replaced.' }

function Invoke-GitHub {
    $output = $input | & gh @args
    if ($LASTEXITCODE) { throw "GitHub refused: gh $($args[0..1] -join ' ')" }
    $output
}

# A second key would cut installed copies off from updates.
$names = Invoke-GitHub variable list --repo $Repository --json name --jq '.[].name'
if ($names -contains 'TOWNPORTAL_UPDATE_PUBLIC_KEY') { throw 'This repository already has a release key.' }

$rsa = [Security.Cryptography.RSA]::Create(4096)
try {
    $private = $rsa.ExportPkcs8PrivateKey()
    $file = [IO.File]::Open($KeyFile, 'CreateNew')
    try { $file.Write($private) } finally { $file.Dispose() }

    # Only version tags may use the environment that holds the secret.
    '{"deployment_branch_policy":{"protected_branches":false,"custom_branch_policies":true}}' |
        Invoke-GitHub api -X PUT "repos/$Repository/environments/release" --input - | Out-Null
    $policies = "repos/$Repository/environments/release/deployment-branch-policies"
    if ((Invoke-GitHub api $policies --jq '.branch_policies[].name') -notcontains 'v*') {
        Invoke-GitHub api -X POST $policies -f 'name=v*' -f type=tag | Out-Null
    }
    [Convert]::ToBase64String($private) | Invoke-GitHub secret set TOWNPORTAL_SIGNING_KEY --env release --repo $Repository
    Invoke-GitHub variable set TOWNPORTAL_UPDATE_FEED --repo $Repository --body $Feed
    # Last, because the check above treats it as the sign that everything is in place.
    Invoke-GitHub variable set TOWNPORTAL_UPDATE_PUBLIC_KEY --repo $Repository --body ([Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()))
}
finally { $rsa.Dispose() }
Write-Host 'The release key is ready. Back up the key file offline and keep it private.'
