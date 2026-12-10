param(
    [Parameter(Mandatory = $true)][string]$Name,
    [Parameter(Mandatory = $true)][string]$GameRoot,
    [Parameter(Mandatory = $true)][string]$TypeName,
    [Parameter(Mandatory = $true)][string]$CurrentNames,
    [Parameter(Mandatory = $true)][string]$MapNames
)

$ErrorActionPreference = 'Stop'
$assemblyPath = Join-Path $GameRoot 'EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll'
if (-not (Test-Path -LiteralPath $assemblyPath)) {
    throw "[$Name] Missing Assembly-CSharp.dll: $assemblyPath"
}

$assembly = [Reflection.Assembly]::LoadFrom($assemblyPath)
$type = $assembly.GetType($TypeName, $false)
if ($null -eq $type) {
    throw "[$Name] Missing type: $TypeName"
}

$flags = [Reflection.BindingFlags]'Instance,Static,Public,NonPublic'
$memberNames = @($type.GetProperties($flags).Name) + @($type.GetFields($flags).Name)

$currentCandidates = $CurrentNames.Split(',')
$mapCandidates = $MapNames.Split(',')

if (-not ($currentCandidates | Where-Object { $memberNames -ccontains $_ })) {
    throw "[$Name] Missing current-language member"
}
if (-not ($mapCandidates | Where-Object { $memberNames -ccontains $_ })) {
    throw "[$Name] Missing locale-font map"
}
if ($null -eq $type.GetMethod('AddLocaleUpdateListener', $flags, $null, [type[]]@([Action]), $null)) {
    throw "[$Name] Missing locale update listener"
}

Write-Host "[$Name] LocaleManager contract OK" -ForegroundColor Green
