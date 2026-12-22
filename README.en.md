# Volcano Font Replacer

[简体中文](README.md) · **English**

<img src="assets/FontReplacer-Mod-Icon.png" alt="Volcano Font Replacer mod icon" width="240">

Volcano Font Replacer is a multilingual BepInEx font mod for SPT (Escape from Tarkov). It detects the current game language and applies the font choices and scale saved for that language.

> `main` targets the SPT 5.0 release (IL2CPP) only. For SPT 3.11, 4.0 and 4.1 on Mono, see [4.1-legacy](https://github.com/VolcanoVVV/SPT-FontReplace/tree/4.1-legacy).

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

The plugin GUID is `com.volcano.fontreplacer`. When upgrading from 1.4.1 on SPT 5.0 BE, keep `BepInEx/config/com.volcano.fontreplacer.cfg` and the `Font` directory. Replace only the DLL.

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
- The plugin replaces individual text components within scope. The game manages its global TMP default font and localization font mappings.
- Harmony hooks cover TMP and legacy UGUI text components created or reused during gameplay.

## Build and verification

Use the .NET 10 SDK. Start SPT 5.0 once to generate matching assemblies in `BepInEx/interop`. Run the following command in PowerShell 7.

```powershell
.\tools\Build-All.ps1 -Il2CppGamePath "D:\SPT-5.0"
```

The script builds Release, runs font switching and subtitle exclusion tests, and checks the text hooks and F12 reflection targets. Add `-Deploy` to copy the DLL to that game installation after the checks pass. The default output is `bin/IL2CPP/Release/net10.0/FontReplace.dll`.

To build the DLL alone, run the following command.

```powershell
dotnet build FontReplace.sln -c Release -p:GameVersionPath="D:\SPT-5.0"
```

In game, check language profiles, main and Western fonts, original English letters and digits, and font size. With Volcano-Subtitle installed, verify that changing the HUD font leaves story captions, combat subtitles, danmaku, 3D bubbles and previews unchanged.

## Limitations

Mixed-font rendering applies to TextMesh Pro. **Use Original English Letters and Digits** is off by default for every language. When enabled, original Western glyphs retain the text component's spacing and compatible material presets. **Font Size** scales the selected main font.
