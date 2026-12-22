# Volcano Font Replacer

[简体中文](README.md) · **English**

<img src="assets/FontReplacer-Mod-Icon.png" alt="Volcano Font Replacer mod icon" width="240">

Volcano Font Replacer is a multilingual BepInEx font mod for SPT (Escape from Tarkov). It detects the current game language and applies the font choices and scale saved for that language.

> `4.1-legacy` preserves the multi-target project. 1.4.10 is the final 4.1 compatibility update. For the SPT 5.0 release, use [main](https://github.com/VolcanoVVV/SPT-FontReplace/tree/main).

## Language profiles

| Profile | Recognized locales |
| --- | --- |
| Chinese | `ch`, `cn`, `zh`, `zh-CN`, and other Chinese variants |
| English | `en`, `en-*` |
| Russian | `ru`, `ru-*` |
| Japanese | `jp`, `ja`, `ja-*` |
| Korean | `kr`, `ko`, `ko-*` |

F12 shows **Font**, **Western Font**, **Font Size**, and **Use Original English Letters and Digits** in that order. The separate **Western Font** picker is available for Chinese, Japanese, Korean, Russian, and Thai. In English and other Latin-script interfaces, choose your custom font with **Font**.

Each game language saves its own font settings. Changing the game language applies the corresponding profile and updates the settings shown in F12. The mod title in F12 is 「火山家的字体更换」 in Chinese and `Volcano-FontReplacer` in all other languages. F12 labels are localized for the five languages in the table and use English for other languages. Other game locales get their own profiles on first use, so `es` and `es-mx` can have different settings.

For Latin letters, digits, and related punctuation, the mod tries the original English font when enabled, then your chosen Western font, then the main font for the current language. Chinese, Japanese, Korean, and Cyrillic glyphs use the main font and its fallbacks. Leave **Font** empty to keep each text component's original font as a fallback. **Font Size** scales the selected main font.

## Installation

1. Place `FontReplace.dll` in `BepInEx/plugins/FontReplace`.
2. Create a `Font` folder next to the DLL.
3. Add `.ttf` or `.otf` files, or Unity AssetBundles that contain a `TMP_FontAsset`, to the `Font` folder.
4. Launch the game and press F12. Choose a font from the **Font** or **Western Font** dropdown, then click **Apply**. Click **Refresh** after adding new files.

The plugin GUID is `com.volcano.fontreplacer`. On startup, the mod migrates `hiddenhiragi.Volcano.fontreplace.cfg` if the new configuration file does not exist yet.

You can use individual TTF and OTF files directly from the mod folder. TextMesh Pro adds glyphs to its atlas as needed and can use the game's fallback fonts for missing glyphs. Keep source files in place while using them. Legacy `UnityEngine.UI.Text` components keep their game font when you import a TTF or OTF directly.

For AssetBundles, the mod first looks for a `TMP_FontAsset` with the same name as the file, then uses the first `TMP_FontAsset` in the bundle if there is no match. A font asset without a `sourceFontFile` can still be used by TMP, while legacy `UnityEngine.UI.Text` needs that source font to use it.

## GUI exclusions

**Exclude all VolcanoSubtitle UI** is enabled by default and covers these elements.

- Combat subtitles, story captions, danmaku, and the 3D speech bubble overlay
- VolcanoSubtitle settings and previews
- Dialogue filters
- Debug and diagnostics panels

Volcano-Subtitle 2.4.2 also reads `BepInEx/plugins/FontReplace/Font`. Choose fonts separately for each channel in Subtitle settings and leave this exclusion enabled.

To exclude another mod's GUI, follow these steps.

1. Enable **Exclude selected mod GUIs**.
2. Add a stable GameObject root name under **Excluded GUI Root Names**.
3. If you cannot identify a stable root name, use **Excluded Assembly/Type Keywords**. The mod checks assembly names and fully qualified type names of `MonoBehaviour` components on the text object's ancestors.

Separate values with semicolons, commas, or line breaks. Assembly and type matching runs only when enabled because it costs more than root-name matching. Enable advanced settings in Configuration Manager to see the GUI exclusion options.

## Font restoration and loading

- On a language change, the mod updates or restores tracked text components. Disabling or unloading the mod also restores inactive tracked components in loaded scenes.
- The mod restores the original font of each text component it tracked and replaced.
- Font paths accept filenames within the `Font` directory.
- If a font fails to load, the active selection is preserved.
- **Apply** queues changes for active text in loaded scenes and saves the selection after it has been applied.
- Both builds replace individual text components within scope. The game manages its global TMP default font and localization font mappings.
- Harmony hooks cover TMP and legacy UGUI text components created or reused during gameplay.

## Mono and IL2CPP builds

Both runtimes share the font replacement logic. Conditional compilation adapts the plugin entry points and Unity and LocaleManager interop.

- `FontReplace.csproj` targets BepInEx 5 on Mono for SPT 3.11, 4.0, and 4.1.
- `FontReplace.IL2CPP.csproj` targets SPT 5.0 BE on BepInXDX 6 IL2CPP and .NET 10.
- Both projects produce a file named `FontReplace.dll`. Install the build for your runtime in each game installation.

The IL2CPP plugin uses an injected `MonoBehaviour` for coroutines and unload callbacks. It uses native interop types for delegates, typed AssetBundle loading, TMP fallback lists, and the LocaleManager font dictionary.

## Build

The Mono release configurations are `Release-3.11`, `Release-4.0`, and `Release-4.1`. If the default development installation is unavailable, pass your game path explicitly.

```powershell
dotnet build FontReplace.csproj -c Release-4.1 -p:GameVersionPath="D:\SPT-4.1"
```

The 5.0 IL2CPP build requires the .NET 10 SDK and assemblies from the target installation's `BepInEx/core` and `BepInEx/interop` folders. Launch that installation once to generate the interop assemblies.

```powershell
dotnet build FontReplace.IL2CPP.csproj -c Release -p:GameVersionPath="D:\SPT-5.0"
```

The projects use the repository's default 4.1debug and 5.0debug development paths when available. The default outputs are listed below.

| Build | Output |
| --- | --- |
| Mono 4.1 | `bin/Release-4.1/netstandard2.1/FontReplace.dll` |
| IL2CPP 5.0 | `bin/IL2CPP/Release/net10.0/FontReplace.dll` |

In Visual Studio, the `Release-4.1` and `Release-5.0-IL2CPP` solution configurations build their corresponding runtime projects.

Build all four targets and run the release checks with this command.

```powershell
.\tools\Build-All.ps1
```

Use `-Game311`, `-Game40`, `-MonoGamePath`, and `-Il2CppGamePath` to override game paths. Add `-Deploy` to deploy the 4.1 and 5.0 builds after all checks pass.

To copy a build to a game installation, enable deployment explicitly.

```powershell
dotnet build FontReplace.csproj -c Release-4.1 -p:DeployOnBuild=true
dotnet build FontReplace.IL2CPP.csproj -c Release -p:DeployOnBuild=true
```

Use `GamePluginPath` to select the game plugin directory. The Mono build also supports `PackagePluginPath` for copying the DLL to a packaging directory.

## Release checklist

- Build all three Mono release configurations and the IL2CPP release configuration with zero warnings and errors.
- Run `tools/Test-Compatibility.ps1` to check the LocaleManager contract for the three Mono targets. The typed IL2CPP build checks the 5.0 contract at compile time.
- Run `dotnet run --project tools/FontWork.Tests -c Release` to verify that the font queue batches work across frames and handles applying, cancelling, and recovering from failed changes.
- Check startup, language changes, font bundle changes, and scaling for all five localized profiles.
- Check disabling and re-enabling the mod, along with invalid, empty, and damaged font bundles.
- Check that the VolcanoSubtitle settings, filters, subtitles, danmaku, and 3D speech bubbles retain their fonts.
- Include the README, changelog, license, and the licenses and attributions for any distributed fonts.

## Limitations

Mixed-font rendering applies to TextMesh Pro. **Use Original English Letters and Digits** is off by default for every language. When enabled, original Western glyphs retain the text component's spacing and compatible material presets. **Font Size** scales the selected main font.
