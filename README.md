# Volcano Font Replacer

**简体中文** · [English](README.en.md)

<img src="assets/FontReplacer-Mod-Icon.png" alt="Volcano Font Replacer 模组图标" width="240">

面向 SPT/Escape from Tarkov 的 BepInEx 多语言字体切换插件。插件会读取游戏当前语言，并自动应用该语言选定的字体和缩放设置。

> `4.1-legacy` 保留原多版本工程，1.4.10 是最后一次 4.1 兼容更新。SPT 5.0 正式版请使用 [main](https://github.com/VolcanoVVV/SPT-FontReplace/tree/main)。

## 支持的语言配置

| 配置 | 识别的 locale |
| --- | --- |
| 中文 | `ch`、`cn`、`zh`、`zh-CN` 等 |
| 英文 | `en`、`en-*` |
| 俄文 | `ru`、`ru-*` |
| 日文 | `jp`、`ja`、`ja-*` |
| 韩文 | `kr`、`ko`、`ko-*` |

F12 从上到下显示「字体切换」「西文字体」「字体尺寸」「使用原版英文数字」。单独的「西文字体」适用于中文、日文、韩文、俄文和泰文。英语等使用拉丁字母的界面通过「字体切换」选择自定义字体。

各游戏语言独立保存字体设置。切换游戏语言后，模组自动应用该语言的配置，F12 也随之切换。中文界面的模组标题为「火山家的字体更换」，其他语言显示 `Volcano-FontReplacer`。表中以外的游戏语言会在首次使用时创建独立配置，例如 `es` 和 `es-mx`。F12 为表中五种语言提供界面翻译，其余语言使用英文标签。

西文字形依次从已启用的原版英文字体、自选西文字体和当前语言字体中查找。西文选项涵盖拉丁字母、数字和相应的标点。中文、日文、韩文和西里尔字母仍由当前语言字体及其回退字体处理。「字体切换」留空时，控件原有字体作为回退。「字体尺寸」调整当前语言所选主字体的比例。

## 安装

1. 将 `FontReplace.dll` 放入 `BepInEx/plugins/FontReplace`。
2. 在同一目录创建 `Font` 文件夹。
3. 将 `.ttf`、`.otf` 或包含 `TMP_FontAsset` 的 Unity AssetBundle 放入 `Font`。
4. 启动游戏，按 F12 打开「字体切换」或「西文字体」的下拉列表，选好字体后点击「应用」。添加了新文件时，点「刷新」更新列表。

插件 GUID 为 `com.volcano.fontreplacer`。首次启动时，如果新配置文件还不存在，插件会将旧的 `hiddenhiragi.Volcano.fontreplace.cfg` 迁移到新的配置文件。

直接导入支持单字体 TTF 和 OTF，无需安装到系统。TextMesh Pro 会在用到新字形时扩展图集，缺字可由游戏字体回退链补充。使用期间请保留源文件。直接导入时，旧版 `UnityEngine.UI.Text` 使用游戏字体。

字体包内优先查找与文件同名的 `TMP_FontAsset`，找不到时使用包内第一个 `TMP_FontAsset`。如果字体资产没有 `sourceFontFile`，TMP 文本仍可使用，但旧版 `UnityEngine.UI.Text` 无法应用该字体。

## GUI 排除

默认启用“排除 VolcanoSubtitle 全部界面”，覆盖以下范围：

- 战斗字幕、剧情旁白、弹幕和独立的 3D 气泡画布；
- VolcanoSubtitle 设置窗口和预览面板；
- 台词过滤面板；
- 台词调试和诊断界面。

Volcano-Subtitle 2.4.2 可读取 `BepInEx/plugins/FontReplace/Font`，在字幕设置中独立选择各频道字体即可。无需关闭此排除项。

如需排除其他 Mod 的 GUI：

1. 启用“排除指定 Mod GUI”。
2. 优先在“额外排除的 GUI 根节点”填写稳定的 GameObject 根节点名。
3. 根节点无法确定时，再填写“排除的程序集或类型关键字”。插件会检查文本对象祖先上的 `MonoBehaviour` 程序集名和完整类型名。

多个值可用分号、逗号或换行分隔。程序集/类型检测比根节点匹配开销更高，因此默认关闭。

GUI 排除区的开关和匹配规则均属于进阶选项，需要在 Configuration Manager 中启用“显示进阶设置”后查看。

## 恢复与安全策略

- 语言切换、关闭模组和插件卸载时，插件按记录更新或恢复已替换的文本组件。关闭或卸载时也会恢复仍在已加载场景中的非活动组件。
- 只恢复插件实际记录并替换过的文本，不会把所有文本强制改成同一个默认字体。
- 字体路径只接受 `Font` 目录内的文件名，拒绝目录穿越路径。
- 字体加载失败时保留已应用的字体选择。
- F12 Apply 会排队处理，只刷新已加载场景中的活动文本，并在应用完成后保存字体选择。
- 两种运行时都直接替换符合范围规则的文本组件。全局 TMP 默认字体和游戏本地化字体映射由游戏管理。
- Harmony 动态文本监听覆盖运行时新建或复用的 TMP 和旧 UGUI 文本。

## Mono / IL2CPP 双版本

仓库中的字体逻辑由两种运行时共用，入口与 Unity/LocaleManager 互操作通过条件编译适配：

- `FontReplace.csproj`：BepInEx 5 Mono，适用于 SPT 3.11、4.0、4.1；
- `FontReplace.IL2CPP.csproj` 对应 SPT 5.0debug 的 BepInXDX 6 IL2CPP 与 .NET 10。
- 两种产物都叫 `FontReplace.dll`，但不能跨运行时混用，也不要同时放进同一个游戏目录。

IL2CPP 版使用一个注入的 `MonoBehaviour` 承载协程和卸载回调，并针对 IL2CPP 的委托、AssetBundle 类型加载、TMP fallback 列表及 LocaleManager 字体字典使用原生互操作类型。

## 构建

Mono 目标配置：

- `Release-3.11`
- `Release-4.0`
- `Release-4.1`

本机默认开发路径存在时会自动采用；其他环境需要传入目标游戏路径：

```powershell
dotnet build FontReplace.csproj -c Release-4.1 -p:GameVersionPath="D:\SPT-4.1"
```

构建 IL2CPP 5.0 需要 .NET 10 SDK，以及目标安装的 `BepInEx/core` 和 `BepInEx/interop` 程序集。首次构建前先让该安装启动一次以生成 interop。

```powershell
dotnet build FontReplace.IL2CPP.csproj -c Release -p:GameVersionPath="D:\SPT-5.0"
```

本仓库默认开发路径存在时，两种工程都会自动选择对应的 4.1debug / 5.0debug 目录。默认输出位置：

- Mono 4.1：`bin/Release-4.1/netstandard2.1/FontReplace.dll`
- IL2CPP 5.0：`bin/IL2CPP/Release/net10.0/FontReplace.dll`

Visual Studio 中也可以直接选择解决方案配置 `Release-4.1` 或 `Release-5.0-IL2CPP`，相应配置只会构建目标运行时的工程。

构建四个目标并运行发布检查：

```powershell
.\tools\Build-All.ps1
```

可用 `-Game311`、`-Game40`、`-MonoGamePath`、`-Il2CppGamePath` 覆盖游戏目录。追加 `-Deploy` 会在全部检查通过后部署 4.1 和 5.0。

普通构建只生成 DLL，不会覆盖游戏安装。需要部署时显式启用：

```powershell
dotnet build FontReplace.csproj -c Release-4.1 -p:DeployOnBuild=true
```

IL2CPP 的部署方式相同：

```powershell
dotnet build FontReplace.IL2CPP.csproj -c Release -p:DeployOnBuild=true
```

可通过 `GamePluginPath` 指定游戏插件目录。Mono 构建还支持 `PackagePluginPath`，用于将 DLL 复制到打包目录。

## 发布检查清单

- Mono 三个 Release 配置与 IL2CPP Release 均以 0 warning / 0 error 编译；
- 运行 `tools/Test-Compatibility.ps1` 检查三个 Mono 目标的 LocaleManager 契约；IL2CPP 5.0 契约由强类型构建直接校验；
- 运行 `dotnet run --project tools/FontWork.Tests -c Release`，检查字体切换队列的分帧、提交、取消和失败回退行为；
- 分别测试五种语言的启动、局内切换、字体包切换和缩放；
- 测试禁用/重新启用以及错误、空、损坏字体包；
- 测试 VolcanoSubtitle 设置、过滤器、字幕、弹幕和 3D 气泡字体不受影响；
- 包含 README、CHANGELOG、LICENSE，以及所分发字体各自的许可证与署名。

## 已知限制

混排功能适用于 TextMesh Pro。「使用原版英文数字」在每种语言中默认关闭。开启后，原版西文字形沿用原控件的字距和兼容的材质预设。「字体尺寸」作用于当前语言所选的主字体。
