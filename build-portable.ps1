# Builds the portable FluentTube exe: powershell -ExecutionPolicy Bypass -File .\build-portable.ps1 -Version 0.2.0
# Output: dist\FluentTube-<Version>-win-x64-portable.exe (single file, x64, no install needed).
# Requires libmpv-2.dll at ..\libmpv\libmpv-2.dll relative to this repo root
# (the csproj copies it next to the exe at publish time).
param([string]$Version = "0.2.0")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Push-Location $root
try {
    cargo build --release
    if ($LASTEXITCODE -ne 0) { throw "cargo build failed" }

    $out = "$root\dist"
    New-Item -ItemType Directory -Force $out | Out-Null
    Push-Location app
    dotnet publish -c Release -r win-x64 -p:Platform=x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -o "$out\publish"
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
    Pop-Location

    $exe = "$out\FluentTube-$Version-win-x64-portable.exe"
    Copy-Item "$out\publish\FluentTube.exe" $exe -Force
    Write-Host "Portable build ready: $exe"
}
finally { Pop-Location -ErrorAction SilentlyContinue }
