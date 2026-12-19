# Developer packaging. Only the independent management target is included.
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\D3Sanctuary'),
    [switch]$NoRestore,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $dotnet = (Get-Command dotnet.exe -ErrorAction SilentlyContinue).Source
    if (!$dotnet -and (Test-Path build/sdk/dotnet.exe)) { $dotnet = (Resolve-Path build/sdk/dotnet.exe).Path }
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
    $options = @('-c','Release','-p:UseSharedCompilation=false')
    if ($NoRestore) { $options += '--no-restore' }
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
    Get-FileHash dist/D3TownPortal.exe -Algorithm SHA256 | Select-Object Hash
}
finally { Pop-Location }
