param(
    [string]$Il2CppGamePath = 'V:\EFToffline\EFToffline - 5.0debug',
    [switch]$Deploy
)

$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'FontReplace.IL2CPP.csproj'
$game = (Resolve-Path -LiteralPath $Il2CppGamePath).Path

& dotnet build $project -c Release "-p:GameVersionPath=$game" -p:DeployOnBuild=false
if ($LASTEXITCODE -ne 0) { throw 'SPT 5.0 IL2CPP build failed.' }

& dotnet run --project (Join-Path $PSScriptRoot 'FontWork.Tests') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Font regression tests failed.' }

& (Join-Path $PSScriptRoot 'Test-Compatibility.ps1') -GameRoot $game

if ($Deploy) {
    & dotnet build $project -c Release --no-restore "-p:GameVersionPath=$game" -p:DeployOnBuild=true
    if ($LASTEXITCODE -ne 0) { throw 'Deployment failed.' }
}
Write-Host 'SPT 5.0 IL2CPP build and checks passed.' -ForegroundColor Green
