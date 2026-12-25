# Developer packaging. Only the independent management target is included.
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\D3Sanctuary'),
    [string]$AppVersion = '0.3.2',
    [string]$UpdateFeed = '',
    [string]$SigningKey = '',
    [string]$UpdatePublicKey = '',
    [switch]$NoRestore,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    # A PC can have dotnet.exe with only the runtime, or with another SDK.
    $dotnet = @((Get-Command dotnet.exe -All -ErrorAction SilentlyContinue).Source) + 'build/sdk/dotnet.exe' |
        Where-Object { $_ -and (Test-Path $_) -and ((& $_ --list-sdks) -match '^10\.') } |
        Select-Object -First 1 | ForEach-Object { (Resolve-Path $_).Path }
    if (!$dotnet) { throw 'Install .NET SDK 10.' }
    $cmake = (Get-Command cmake.exe -ErrorAction SilentlyContinue).Source
    if (!$cmake) {
        $finder = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (Test-Path $finder) {
            $cmake = & $finder -latest -products '*' -find 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe' | Select-Object -First 1
        }
    }
    if (!$cmake) { throw 'Install Visual Studio Desktop development with C++ and CMake tools.' }
    & $cmake -S $Source -B build/standalone -A x64 -DBUILD_TESTING=OFF -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded
    if ($LASTEXITCODE) { throw 'Server configuration failed.' }
    & $cmake --build build/standalone --config Release --target d3sanctuary
    if ($LASTEXITCODE -or !(Test-Path build/standalone/Release/d3sanctuary.exe)) { throw 'Server build failed.' }

    # Play's server files: Sanctuary's committed source and the guarded launcher.
    # The game server itself is recovered code, so each player's PC builds it.
    & $cmake -S (Join-Path $Source 'tools/d3-local-launch') -B build/launcher -A x64 -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded
    if ($LASTEXITCODE) { throw 'Launcher configuration failed.' }
    & $cmake --build build/launcher --config Release
    if ($LASTEXITCODE) { throw 'Launcher build failed.' }
    if (git -C $Source status --porcelain) { Write-Warning 'D3Sanctuary has uncommitted changes. The server files hold its last commit only.' }
    $serverFiles = Join-Path $PSScriptRoot 'build/standalone/server-files.zip'
    Remove-Item -LiteralPath $serverFiles -ErrorAction SilentlyContinue
    $programs = 'd3-local-launch.exe', 'loopback_guard.dll' | ForEach-Object { "--add-file=$(Join-Path $PSScriptRoot "build/launcher/Release/$_")" }
    git -C $Source -c core.autocrlf=false archive --format=zip "--output=$serverFiles" '--prefix=bin/' @programs '--prefix=' HEAD
    if ($LASTEXITCODE) { throw 'Packing the server files failed.' }

    if ($AppVersion -notmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$') { throw 'Use a three-part application version.' }
    if ($UpdateFeed -and ((!$SigningKey -and !$UpdatePublicKey) -or ([uri]$UpdateFeed).Scheme -ne 'https' -or !$UpdateFeed.EndsWith('/'))) {
        throw 'Provide an HTTPS directory ending in / and a signing or public key for release builds.'
    }
    if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Run Build.ps1 using PowerShell 7.' }
    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    if ($UpdatePublicKey) {
        if ($SigningKey) { throw 'Choose either deferred signing or a local signing key.' }
        $read = 0
        $rsa.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($UpdatePublicKey), [ref]$read)
    } else {
        if (!$SigningKey) {
            $SigningKey = Join-Path $PSScriptRoot 'local/update-dev.pk8'
            if (!(Test-Path -LiteralPath $SigningKey)) {
                New-Item -ItemType Directory -Path local -Force | Out-Null
                $keyFile = [IO.File]::Open($SigningKey, 'CreateNew')
                try { $keyFile.Write($rsa.ExportPkcs8PrivateKey()) } finally { $keyFile.Dispose() }
            }
        }
        $read = 0
        $rsa.ImportPkcs8PrivateKey([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $SigningKey).Path), [ref]$read)
    }
    if ($rsa.KeySize -lt 3072) { throw 'Use a 3072-bit or larger RSA signing key.' }
    @{ Feed = $UpdateFeed; Key = [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()) } |
        ConvertTo-Json | Set-Content build/update-channel.json -Encoding utf8NoBOM
    $options = @("-p:Version=$AppVersion", '-c','Release','-m:1','-p:UseSharedCompilation=false')
    if ($NoRestore) { $options += '--no-restore' }

    # Development packages can share a Sanctuary version. Keep the original
    # revision when repackaging exactly the same server executable.
    $manifest = 'build/standalone/bundle.json'
    $version = (Select-String -Path 'build/standalone/CMakeCache.txt' -Pattern '^CMAKE_PROJECT_VERSION:STATIC=').Line
    if (!$version) { throw 'Missing Sanctuary version.' }
    $bundle = [ordered]@{
        Version = $version.Split('=')[1]
        Revision = [DateTime]::UtcNow.Ticks
        Server = (Get-FileHash build/standalone/Release/d3sanctuary.exe -Algorithm SHA256).Hash
    }
    if (Test-Path $manifest) {
        $old = Get-Content $manifest -Raw | ConvertFrom-Json
        if ($old.Server -eq $bundle.Server -and $old.Version -eq $bundle.Version) {
            $bundle.Revision = $old.Revision
        }
    }
    $bundle | ConvertTo-Json | Set-Content $manifest -Encoding utf8

    if ($Test) {
        & $dotnet build tests/Checks.csproj @options
        if ($LASTEXITCODE) { throw 'Test build failed.' }
        & ./tests/bin/Release/net10.0/win-x64/Checks.exe
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    }
    & $dotnet publish src/TownPortal.csproj @options -o build/publish
    if ($LASTEXITCODE) { throw 'Publish failed.' }
    New-Item -ItemType Directory -Path dist -Force | Out-Null
    Copy-Item -LiteralPath build/publish/D3TownPortal.exe -Destination dist/D3TownPortal.exe -Force
    & ./dist/D3TownPortal.exe --verify-package | Out-Null
    if ($LASTEXITCODE) { throw 'The packaged application failed its offline check.' }
    if ($UpdatePublicKey) {
        Write-Output 'Offline package check passed. Sign the manifest in the release job.'
    } else {
        & ./tools/Sign-Update.ps1 -Version $AppVersion -Key $rsa
        & ./tools/Verify-Release.ps1 -Version $AppVersion
    }
}
finally { if ($rsa) { $rsa.Dispose() }; Pop-Location }
