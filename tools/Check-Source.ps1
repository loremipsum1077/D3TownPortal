$ErrorActionPreference = 'Stop'
foreach ($script in Get-Item Build.ps1, tools/*.ps1) {
    $errors = $null
    [void][Management.Automation.Language.Parser]::ParseFile($script.FullName, [ref]$null, [ref]$errors)
    if ($errors) { throw $errors[0].Message }
}
[xml]$project = Get-Content src/TownPortal.csproj -Raw
$version = $project.Project.PropertyGroup.Version
if ($version -cnotmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$') { throw 'Invalid app version.' }
if (!(Select-String -Path Build.ps1 -SimpleMatch -Pattern ('$AppVersion = ' + "'$version'"))) { throw 'Build and project versions differ.' }
foreach ($index in 'catalog.json', 'starter.json') {
    $catalog = Get-Content -LiteralPath "examples/community/$index" -Raw | ConvertFrom-Json
    if ($catalog.schema -ne 1 -or !$catalog.packs.Count) { throw 'Invalid sample catalog.' }
    $ids = @{}
    foreach ($pack in $catalog.packs) {
        if (!$pack.id -or $ids.ContainsKey($pack.id) -or $pack.file -notmatch '^[A-Za-z0-9_-]+\.json$') { throw 'Invalid sample listing.' }
        $ids[$pack.id] = $pack
        $file = Join-Path examples/community $pack.file
        $data = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
        if ($data.schema -ne 1 -or $data.pack -cne $pack.id -or (Get-FileHash -LiteralPath $file).Hash -ne $pack.sha256) {
            throw "Sample metadata mismatch for $file"
        }
    }
    foreach ($pack in $catalog.packs) {
        foreach ($need in $pack.requires) {
            $dependency = $ids[$need.id]
            if (!$dependency -or $dependency.id -cne $need.id -or [version]$dependency.version -lt [version]$need.minimum) {
                throw "Unmet sample dependency for $($pack.id)"
            }
        }
    }
    Write-Host "Checked version $version and $($ids.Count) packs in $index."
}
