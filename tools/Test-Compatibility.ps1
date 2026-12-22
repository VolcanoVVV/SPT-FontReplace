param(
    [string]$GameRoot = 'V:\EFToffline\EFToffline - 5.0debug'
)

$ErrorActionPreference = 'Stop'
$bep = Join-Path $GameRoot 'BepInEx'
Add-Type -Path (Join-Path $bep 'core\Mono.Cecil.dll')

# Check the targets looked up by Harmony or reflection without loading Unity.
function Test-AssemblyMethods {
    param([string]$Path, [hashtable]$Expected)
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Path)
    try {
        foreach ($typeName in $Expected.Keys) {
            $type = $assembly.MainModule.GetType($typeName)
            foreach ($signature in $Expected[$typeName]) {
                if (!$type -or $type.Methods.FullName -cnotcontains "System.Void ${typeName}::$signature") {
                    throw "Missing method in ${Path}: ${typeName}::$signature"
                }
            }
        }
    } finally {
        $assembly.Dispose()
    }
}

Test-AssemblyMethods (Join-Path $bep 'interop\Unity.TextMeshPro.dll') @{
    'TMPro.TMP_Text' = 'set_text(System.String)'
    'TMPro.TextMeshProUGUI' = 'OnEnable()'
    'TMPro.TextMeshPro' = 'OnEnable()'
}
Test-AssemblyMethods (Join-Path $bep 'interop\UnityEngine.UI.dll') @{
    'UnityEngine.UI.Text' = @('set_text(System.String)', 'OnEnable()')
}
Test-AssemblyMethods (Join-Path $bep 'core\BepInEx.Core.dll') @{
    'BepInEx.BepInPlugin' = 'set_Name(System.String)'
}

$manager = Join-Path $bep 'plugins\sptushonka\ConfigurationManager\ConfigurationManager.dll'
if (Test-Path -LiteralPath $manager) {
    Test-AssemblyMethods $manager @{
        'ConfigurationManager.ConfigurationManager' = 'BuildSettingList()'
        'ConfigurationManager.SettingSearcher' = 'CollectSettings(System.Collections.Generic.IEnumerable`1<ConfigurationManager.SettingEntryBase>&,System.Collections.Generic.List`1<System.String>&,System.Boolean)'
    }
} else {
    Write-Warning 'Bundled Configuration Manager not found. Skipping F12 checks.'
}
Write-Host 'SPT 5.0 reflection target checks passed.' -ForegroundColor Green
