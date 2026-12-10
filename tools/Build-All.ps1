param(
    [string]$MonoGamePath = 'V:\EFToffline\EFToffline - 4.1debug',
    [string]$Il2CppGamePath = 'V:\EFToffline\EFToffline - 5.0debug',
    [switch]$Deploy,
    [string]$Game311 = 'V:\EFToffline\EFToffline - 3.11.0debug',
    [string]$Game40 = 'V:\EFToffline\EFToffline - 4.0debug'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot

function Invoke-Build {
    param(
        [string]$Project,
        [string]$Configuration,
        [string]$GamePath,
        [switch]$CopyToGame
    )

    $deployValue = if ($CopyToGame) { 'true' } else { 'false' }
    & dotnet build (Join-Path $projectRoot $Project) `
        -c $Configuration `
        "-p:GameVersionPath=$GamePath" `
        "-p:DeployOnBuild=$deployValue"

    if ($LASTEXITCODE -ne 0) {
        throw "$Project ($Configuration) build failed with exit code $LASTEXITCODE."
    }
}

Invoke-Build -Project 'FontReplace.csproj' -Configuration 'Release-3.11' -GamePath $Game311
Invoke-Build -Project 'FontReplace.csproj' -Configuration 'Release-4.0' -GamePath $Game40
Invoke-Build -Project 'FontReplace.csproj' -Configuration 'Release-4.1' -GamePath $MonoGamePath
Invoke-Build -Project 'FontReplace.IL2CPP.csproj' -Configuration 'Release' -GamePath $Il2CppGamePath

& dotnet run --project (Join-Path $PSScriptRoot 'FontWork.Tests') -c Release
if ($LASTEXITCODE -ne 0) {
    throw 'Font work regression tests failed.'
}

& (Join-Path $PSScriptRoot 'Test-Compatibility.ps1') -Game311 $Game311 -Game40 $Game40 -Game41 $MonoGamePath

if ($Deploy) {
    Invoke-Build -Project 'FontReplace.csproj' -Configuration 'Release-4.1' -GamePath $MonoGamePath -CopyToGame
    Invoke-Build -Project 'FontReplace.IL2CPP.csproj' -Configuration 'Release' -GamePath $Il2CppGamePath -CopyToGame
}

Write-Host 'Four build targets and release checks passed.' -ForegroundColor Green
