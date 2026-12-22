using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
#if IL2CPP
using BepInEx.Unity.IL2CPP;
#endif

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private readonly Dictionary<string, ConfigurationManagerAttributes> _localizedUi =
            new Dictionary<string, ConfigurationManagerAttributes>(StringComparer.Ordinal);
        private static readonly MethodInfo? PluginNameSetter =
            typeof(BepInEx.BepInPlugin).GetProperty(nameof(BepInEx.BepInPlugin.Name))?.GetSetMethod(nonPublic: true);
        private Harmony? _configTitleHarmony;
        private ConfigEntryBase? _openFontDropdown;
        private Vector2 _fontDropdownScroll;

        private void InitConfig()
        {
            MigrateLegacyConfig();
            _modEnabled = BindLocalized(
                ModSection, "启用模组", true, null, "enabled",
                new ConfigurationManagerAttributes { HideDefaultButton = false });

            BindLanguageProfile(ChineseLocaleKey, ChineseFontSection);
            BindLanguageProfile(EnglishLocaleKey, EnglishFontSection);
            BindLanguageProfile(RussianLocaleKey, RussianFontSection);
            BindLanguageProfile(JapaneseLocaleKey, JapaneseFontSection);
            BindLanguageProfile(KoreanLocaleKey, KoreanFontSection);

            _excludeVolcanoSubtitle = BindLocalized(
                ExclusionSection, "排除 VolcanoSubtitle 全部界面", true, null, "excludeVolcano",
                new ConfigurationManagerAttributes { HideDefaultButton = false, IsAdvanced = true });

            _excludeConfiguredModGui = BindLocalized(
                ExclusionSection, "排除指定 Mod GUI", false, null, "excludeModGui",
                new ConfigurationManagerAttributes { HideDefaultButton = false, IsAdvanced = true });

            _excludedGuiRootNames = BindLocalized(
                ExclusionSection, "额外排除的 GUI 根节点", string.Empty, null, "excludedRoots",
                new ConfigurationManagerAttributes { HideDefaultButton = false, IsAdvanced = true });

            _excludedAssemblyKeywords = BindLocalized(
                ExclusionSection, "排除的程序集或类型关键字", string.Empty, null, "excludedAssemblies",
                new ConfigurationManagerAttributes { HideDefaultButton = false, IsAdvanced = true });

            _modEnabled.SettingChanged += OnModEnabledSettingChanged;
            _excludeVolcanoSubtitle.SettingChanged += OnExclusionSettingChanged;
            _excludeConfiguredModGui.SettingChanged += OnExclusionSettingChanged;
            _excludedGuiRootNames.SettingChanged += OnExclusionSettingChanged;
            _excludedAssemblyKeywords.SettingChanged += OnExclusionSettingChanged;

            RebuildExclusionRules();
            ApplyConfigUiLocalization(_uiLocaleKey);
            ScanFontBundles(true);
        }

        private void MigrateLegacyConfig()
        {
            var path = Config.ConfigFilePath;
            var legacyPath = Path.Combine(Path.GetDirectoryName(path)!, LegacyPluginGuid + ".cfg");
            try
            {
                if (!File.Exists(path) && File.Exists(legacyPath))
                {
                    File.Copy(legacyPath, path, overwrite: false);
                    Config.Reload();
                    Logger.LogInfo("[FontReplace] 已迁移旧 GUID 的字体配置。");
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("[FontReplace] 无法迁移旧 GUID 的字体配置: " + e.Message);
            }
        }

        private ConfigEntry<T> BindLocalized<T>(
            string section,
            string key,
            T defaultValue,
            AcceptableValueBase? acceptableValues,
            string uiId,
            ConfigurationManagerAttributes attributes)
        {
            _localizedUi[uiId] = attributes;
            return Config.Bind(
                section,
                key,
                defaultValue,
                new ConfigDescription(BaseConfigDescription(uiId), acceptableValues, attributes));
        }

        private void BindLanguageProfile(string localeKey, string section)
        {
            var profile = new LanguageFontProfile
            {
                LocaleKey = localeKey
            };

            profile.Bundle = BindLocalized(section, "字体切换", DefaultBundleName, null, localeKey + ".bundle",
                new ConfigurationManagerAttributes { CustomDrawer = DrawFontBundlePicker, HideDefaultButton = true, Order = 3 });
            profile.Scale = BindLocalized(section, "字体缩放", 1.0f, new AcceptableValueRange<float>(0.5f, 2.0f),
                localeKey + ".scale", new ConfigurationManagerAttributes { HideDefaultButton = false, Order = 1 });
            profile.WesternBundle = BindLocalized(section, "西文字体", DefaultBundleName, null, localeKey + ".western",
                new ConfigurationManagerAttributes { CustomDrawer = DrawFontBundlePicker, HideDefaultButton = true, Order = 2 });
            profile.UseOriginalEnglish = BindLocalized(section, "使用原版英文字体", false, null, localeKey + ".originalEnglish",
                new ConfigurationManagerAttributes { HideDefaultButton = false, Order = 0 });

            profile.Bundle.SettingChanged += OnLanguageBundleSettingChanged;
            profile.WesternBundle.SettingChanged += OnLanguageBundleSettingChanged;
            profile.UseOriginalEnglish.SettingChanged += OnLanguageBundleSettingChanged;
            profile.Scale.SettingChanged += OnLanguageScaleSettingChanged;

            _fontProfiles[localeKey] = profile;
            _profileByEntry[profile.Bundle] = profile;
            _profileByEntry[profile.WesternBundle] = profile;
            _profileByEntry[profile.UseOriginalEnglish] = profile;
            _profileByEntry[profile.Scale] = profile;
        }

        private static string BaseConfigDescription(string uiId)
        {
            int separator = uiId.IndexOf('.');
            string setting = separator >= 0 ? uiId.Substring(separator + 1) : uiId;
            return setting switch
            {
                "enabled" => "关闭后恢复游戏原版字体，不进行任何字体覆盖。",
                "bundle" => "从 Font 目录选择当前语言的字体。留空时使用游戏原版字体。",
                "scale" => "调整当前语言所选字体的显示比例（1.0 = 字体资源原始大小）。",
                "western" => "自选西文字体优先于当前语言字体，优先级低于原版英文字体。",
                "originalEnglish" => "优先用游戏原版英文字体显示西文和数字。",
                "excludeVolcano" => "不修改 VolcanoSubtitle 的战斗字幕、剧情旁白、弹幕、3D气泡和全部设置/过滤界面。",
                "excludeModGui" => "按额外根节点和程序集/类型关键字排除其他 Mod GUI。",
                "excludedRoots" => "使用分号、逗号或换行分隔，匹配文本对象任意祖先的完整 GameObject 名称。",
                "excludedAssemblies" => "使用分号、逗号或换行分隔，匹配祖先组件的程序集名或完整类型名。",
                _ => string.Empty
            };
        }

        private void UnsubscribeConfigEvents()
        {
            if (_modEnabled != null)
            {
                _modEnabled.SettingChanged -= OnModEnabledSettingChanged;
                _excludeVolcanoSubtitle.SettingChanged -= OnExclusionSettingChanged;
                _excludeConfiguredModGui.SettingChanged -= OnExclusionSettingChanged;
                _excludedGuiRootNames.SettingChanged -= OnExclusionSettingChanged;
                _excludedAssemblyKeywords.SettingChanged -= OnExclusionSettingChanged;
            }

            foreach (var profile in _fontProfiles.Values)
            {
                profile.Bundle.SettingChanged -= OnLanguageBundleSettingChanged;
                profile.WesternBundle.SettingChanged -= OnLanguageBundleSettingChanged;
                profile.UseOriginalEnglish.SettingChanged -= OnLanguageBundleSettingChanged;
                profile.Scale.SettingChanged -= OnLanguageScaleSettingChanged;
            }
        }

        private void OnLanguageBundleSettingChanged(object? sender, EventArgs e)
        {
            if (!_savingFontSelection && sender is ConfigEntryBase entry &&
                _profileByEntry.TryGetValue(entry, out var profile) &&
                (entry != profile.WesternBundle || SupportsSeparateWesternFont(profile.LocaleKey)) &&
                string.Equals(profile.LocaleKey, _currentLocaleKey, StringComparison.OrdinalIgnoreCase))
            {
                QueueFontRefresh("bundleChanged", cancelCurrent: true);
            }
        }

        private void OnLanguageScaleSettingChanged(object? sender, EventArgs e)
        {
            if (sender is ConfigEntryBase entry &&
                _profileByEntry.TryGetValue(entry, out var profile) &&
                string.Equals(profile.LocaleKey, _activeLocaleKey, StringComparison.OrdinalIgnoreCase))
            {
                QueueFontRefresh("scaleChanged");
            }
        }

        private void DrawFontBundlePicker(ConfigEntryBase entry)
        {
            if (!_fontListLoaded)
            {
                ScanFontBundles(true);
            }

            if (!_selectedFontIndices.TryGetValue(entry, out var selectedIndex))
            {
                selectedIndex = FindBundleIndex(entry.BoxedValue as string);
                _selectedFontIndices[entry] = selectedIndex;
            }

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.BeginHorizontal();

            _profileByEntry.TryGetValue(entry, out var profile);
            bool western = entry == profile?.WesternBundle;
            var label = _fontBundleNames.Count > 0 && selectedIndex >= 0 && selectedIndex < _fontBundleNames.Count
                ? (string.IsNullOrEmpty(_fontBundleNames[selectedIndex]) ? UiText(western ? "noWestern" : "gameDefault") : _fontBundleNames[selectedIndex])
                : UiText("noFonts");
            if (GUILayout.Button(label + "  ▾", GUILayout.ExpandWidth(true)) && _fontBundleNames.Count > 0)
            {
                _openFontDropdown = _openFontDropdown == entry ? null : entry;
                _fontDropdownScroll = Vector2.zero;
            }

            if (GUILayout.Button(UiText("refresh"), GUILayout.Width(64)))
            {
                ScanFontBundles(true);
                _forceReloadEntries.Add(entry);
                selectedIndex = _selectedFontIndices.TryGetValue(entry, out var refreshedIndex) ? refreshedIndex : 0;
                int bundleCount = Math.Max(0, _fontBundleNames.Count - 1);
                Logger.LogInfo("[FontReplace] 已重新扫描字体目录，发现字体数量=" + bundleCount);
                ShowFontUiHint(string.Format(UiText("refreshed"), bundleCount));
            }

            if (GUILayout.Button(UiText("apply"), GUILayout.Width(64)) &&
                _fontBundleNames.Count > 0 &&
                selectedIndex >= 0 &&
                selectedIndex < _fontBundleNames.Count)
            {
                if (profile != null)
                {
                    _openFontDropdown = null;
                    QueueFontSelection(profile, _fontBundleNames[selectedIndex], _forceReloadEntries.Remove(entry), western);
                }
            }

            GUILayout.EndHorizontal();
            if (_openFontDropdown == entry)
            {
                _fontDropdownScroll = GUILayout.BeginScrollView(_fontDropdownScroll,
                    GUILayout.Height(Mathf.Min(_fontBundleNames.Count * 27f + 8f, 190f)));
                for (int i = 0; i < _fontBundleNames.Count; i++)
                {
                    string name = _fontBundleNames[i];
                    string option = name.Length == 0 ? UiText(western ? "noWestern" : "gameDefault") : name;
                    if (GUILayout.Button(i == selectedIndex ? "✓ " + option : option))
                    {
                        selectedIndex = i;
                        _openFontDropdown = null;
                    }
                }
                GUILayout.EndScrollView();
            }
            _selectedFontIndices[entry] = selectedIndex;

            if (_fontHintStyle == null)
            {
                _fontHintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontStyle = FontStyle.Bold,
                    wordWrap = true,
                    alignment = TextAnchor.UpperLeft
                };
                _fontHintStyle.normal.textColor = new Color(0.7f, 1f, 0.7f, 1f);
            }

            GUILayout.Space(4);
            string hintMsg = _fontUiHintUntil > 0f && Time.realtimeSinceStartup < _fontUiHintUntil
                ? "> " + _fontUiHint
                : " ";
            GUILayout.Label(hintMsg, _fontHintStyle, GUILayout.ExpandWidth(true), GUILayout.MinHeight(FontHintMinHeight));
            GUILayout.EndVertical();
        }

        private void ShowFontUiHint(string message, float seconds = 2f)
        {
            _fontUiHint = message ?? string.Empty;
            _fontUiHintUntil = Time.realtimeSinceStartup + Mathf.Max(0.5f, seconds);
        }

        private void ScanFontBundles(bool resetSelections)
        {
            try
            {
                _fontBundleNames.Clear();
                _fontBundleNames.Add(string.Empty);
                var fontDir = Path.Combine(pluginDir, FontDirName);
                if (Directory.Exists(fontDir))
                {
                    foreach (var file in Directory.GetFiles(fontDir, "*", SearchOption.TopDirectoryOnly))
                    {
                        var name = Path.GetFileName(file);
                        if (!string.IsNullOrWhiteSpace(name) &&
                            !_fontBundleNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                        {
                            _fontBundleNames.Add(name);
                        }
                    }
                }

                _fontBundleNames.Sort(StringComparer.OrdinalIgnoreCase);
                _fontListLoaded = true;

                if (resetSelections)
                {
                    foreach (var profile in _fontProfiles.Values)
                    {
                        _selectedFontIndices[profile.Bundle] = FindBundleIndex(profile.Bundle.Value);
                        _selectedFontIndices[profile.WesternBundle] = FindBundleIndex(profile.WesternBundle.Value);
                    }
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("[FontReplace] 扫描字体目录时发生异常: " + e);
                _fontBundleNames.Clear();
                _selectedFontIndices.Clear();
                _fontListLoaded = true;
            }
        }

        private int FindBundleIndex(string? current)
        {
            int index = _fontBundleNames.FindIndex(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase));
            return index >= 0 ? index : 0;
        }

        private void ApplyConfigUiLocalization(string locale)
        {
            string nextLocale = NormalizeLocaleKey(locale);
            bool localeChanged = !string.Equals(_uiLocaleKey, nextLocale, StringComparison.OrdinalIgnoreCase);
            _uiLocaleKey = nextLocale;
            ApplyLocalizedPluginTitle();
            if (!localeChanged && _localizedUi["enabled"].DispName != null)
            {
                return;
            }

            _openFontDropdown = null;
            if (nextLocale.Length != 0 && !_fontProfiles.ContainsKey(nextLocale))
            {
                BindLanguageProfile(nextLocale, "1. " + nextLocale);
            }

            foreach (var profile in _fontProfiles.Values)
            {
                foreach (var setting in new[] { "bundle", "scale", "western", "originalEnglish" })
                {
                    _localizedUi[profile.LocaleKey + "." + setting].Browsable = profile.LocaleKey == _uiLocaleKey &&
                        (setting != "western" || SupportsSeparateWesternFont(profile.LocaleKey));
                }
            }

            SetUi("enabled", L("启用模组", "Enable Mod", "Включить мод", "Modを有効化", "모드 활성화"),
                L("关闭后恢复游戏原版字体。", "Restore the original game fonts when disabled.", "При отключении восстанавливает оригинальные шрифты игры。", "無効にするとゲーム標準フォントへ戻します。", "비활성화하면 게임 기본 글꼴로 복원합니다。"), Category("mod"));

            foreach (var key in _fontProfiles.Keys)
            {
                SetUi(key + ".bundle", L("字体切换\n", "Font\n", "Шрифт\n", "フォント\n", "글꼴\n"),
                    L("从 Font 目录选择字体包、TTF 或 OTF。留空时使用游戏原版字体。", "Choose a font bundle, TTF or OTF from the Font folder. Leave empty to keep the game font.", "Выберите пакет шрифта, TTF или OTF из папки Font. Пустое значение сохраняет шрифт игры.", "Font フォルダーからフォントバンドル、TTF、OTF を選びます。空欄なら標準フォントを使用します。", "Font 폴더의 글꼴 번들, TTF 또는 OTF를 선택합니다. 비워 두면 게임 기본 글꼴을 사용합니다."),
                    ProfileCategory(key));
                SetUi(key + ".scale", L("字体尺寸", "Font Size", "Размер шрифта", "フォントサイズ", "글꼴 크기"),
                    L("调整当前语言所选字体的显示比例。", "Scale the main font selected for this game language.", "Масштабирует основной шрифт этого языка.", "この言語で選んだメインフォントの倍率を調整します。", "현재 언어에서 선택한 기본 글꼴의 배율을 조정합니다."),
                    ProfileCategory(key));
                SetUi(key + ".western", L("西文字体", "Western Font", "Латинский шрифт", "欧文フォント", "서양 문자 글꼴"),
                    L("自选西文字体优先于当前语言字体，优先级低于原版英文字体。", "Use this font for Latin letters and digits after the original English font and before the main font.", "Используется для латиницы и цифр после оригинального английского шрифта и перед основным.", "英字と数字に、標準英語フォントの次、メインフォントより先に使用します。", "라틴 문자와 숫자에 게임 기본 영문 글꼴 다음, 기본 글꼴보다 먼저 사용합니다."),
                    ProfileCategory(key));
                SetUi(key + ".originalEnglish", L("使用原版英文数字", "Use Original English Letters and Digits", "Оригинальные латинские буквы и цифры", "英字と数字に標準フォントを使用", "영문과 숫자에 게임 기본 글꼴 사용"),
                    L("优先用游戏原版英文字体显示西文和数字。", "Give the original English font first priority for Latin letters and digits.", "Приоритет оригинального английского шрифта для латиницы и цифр.", "英字と数字にゲーム標準英語フォントを優先します。", "라틴 문자와 숫자에 게임 기본 영문 글꼴을 우선합니다."),
                    ProfileCategory(key));
            }

            SetUi("excludeVolcano", L("排除 VolcanoSubtitle 全部界面", "Exclude all VolcanoSubtitle UI", "Исключить весь UI VolcanoSubtitle", "VolcanoSubtitle UIをすべて除外", "VolcanoSubtitle UI 전체 제외"),
                L("不修改战斗字幕、剧情旁白、弹幕、3D气泡、设置窗口、过滤面板和调试界面的字体。", "Do not change fonts in subtitles, story captions, danmaku, 3D bubbles, settings, filters, or debug panels.", "Не изменяет шрифты субтитров, панелей настроек, фильтров и отладки。", "字幕・弾幕・3D吹き出し・設定・フィルター・デバッグ画面を変更しません。", "자막, 탄막, 3D 말풍선, 설정, 필터 및 디버그 패널의 글꼴을 변경하지 않습니다。"), Category("exclude"));
            SetUi("excludeModGui", L("排除指定 Mod GUI", "Exclude selected mod GUIs", "Исключить GUI выбранных модов", "指定Mod GUIを除外", "지정 모드 GUI 제외"),
                L("按下方根节点和程序集/类型关键字排除其他 Mod 界面。", "Exclude other mod interfaces using the root names and assembly/type keywords below.", "Исключает интерфейсы других модов по именам корней и ключевым словам。", "下のルート名とアセンブリ/型キーワードで他ModのUIを除外します。", "아래 루트 이름과 어셈블리/형식 키워드로 다른 모드 UI를 제외합니다。"), Category("exclude"));
            SetUi("excludedRoots", L("额外排除的 GUI 根节点", "Excluded GUI Root Names", "Имена исключённых корней GUI", "除外するGUIルート名", "제외할 GUI 루트 이름"),
                L("使用分号、逗号或换行分隔；匹配文本对象任意祖先的完整名称。", "Separate with semicolons, commas, or new lines; exact-match any ancestor name.", "Разделяйте точкой с запятой, запятой или новой строкой。", "セミコロン・カンマ・改行で区切り、祖先名と完全一致します。", "세미콜론, 쉼표 또는 줄바꿈으로 구분하며 상위 개체 이름과 정확히 일치합니다。"), Category("exclude"));
            SetUi("excludedAssemblies", L("排除的程序集或类型关键字", "Excluded Assembly/Type Keywords", "Ключевые слова сборки/типа", "除外するアセンブリ/型キーワード", "제외할 어셈블리/형식 키워드"),
                L("使用分号、逗号或换行分隔；匹配祖先组件的程序集名或完整类型名。该检测开销较高，仅在开关启用时执行。", "Match ancestor component assembly names or full type names. This check runs only when enabled.", "Сопоставляет сборки или полные имена типов компонентов-предков。", "祖先コンポーネントのアセンブリ名または完全型名に一致します。有効時のみ検査します。", "상위 컴포넌트의 어셈블리 이름 또는 전체 형식 이름을 검사하며 활성화된 경우에만 실행합니다。"), Category("exclude"));

            QueueConfigurationManagerRefresh();
        }

        private void ApplyLocalizedPluginTitle()
        {
#if IL2CPP
            var plugins = IL2CPPChainloader.Instance?.Plugins;
            if (plugins == null || !plugins.TryGetValue(PluginGuid, out var info))
            {
                return;
            }
#else
            var info = Info;
#endif
            var metadata = info?.Metadata;
            string title = _uiLocaleKey == ChineseLocaleKey ? "火山家的字体更换" : "Volcano-FontReplacer";
            if (metadata != null && metadata.Name != title)
            {
                PluginNameSetter?.Invoke(metadata, new object[] { title });
            }
        }

        private void EnsureConfigurationManagerTitlePatch(Type managerType)
        {
            if (_configTitleHarmony != null || PluginNameSetter == null)
            {
                return;
            }

            var searcher = managerType.Assembly.GetType("ConfigurationManager.SettingSearcher");
            var collect = searcher != null ? AccessTools.Method(searcher, "CollectSettings") : null;
            if (collect == null)
            {
                return;
            }

            // The companion localization plugin can rename the same metadata during collection.
            var postfix = new HarmonyMethod(AccessTools.Method(typeof(FontReplacePlugin), nameof(ApplyTitleAfterSettingsCollection)))
            {
                priority = Priority.Last,
                after = new[] { "ConfigurationManager.zh-cn" }
            };
            var harmony = new Harmony(PluginGuid + ".configuration-title");
            harmony.Patch(collect, postfix: postfix);
            _configTitleHarmony = harmony;
        }

        private static void ApplyTitleAfterSettingsCollection()
        {
            s_instance?.ApplyLocalizedPluginTitle();
        }

        private void QueueConfigurationManagerRefresh()
        {
            if (_configManagerRefreshPending)
            {
                return;
            }

            _configManagerRefreshPending = true;
            StartCoroutine(RefreshConfigurationManagerAtEndOfFrame());
        }

        private IEnumerator RefreshConfigurationManagerAtEndOfFrame()
        {
            yield return WaitEndOfFrame;
            _configManagerRefreshPending = false;

            try
            {
#if IL2CPP
                var plugins = IL2CPPChainloader.Instance?.Plugins;
                if (plugins == null ||
                    !plugins.TryGetValue("com.bepis.bepinex.configurationmanager", out var plugin) ||
                    plugin.Instance == null)
                {
                    yield break;
                }

                var manager = plugin.Instance;
                var managerType = manager.GetType();
#else
                Type? managerType = Type.GetType("ConfigurationManager.ConfigurationManager, ConfigurationManager", false);
                if (managerType == null)
                {
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (string.Equals(assembly.GetName().Name, "ConfigurationManager", StringComparison.OrdinalIgnoreCase))
                        {
                            managerType = assembly.GetType("ConfigurationManager.ConfigurationManager", false);
                            break;
                        }
                    }
                }

                if (managerType == null)
                {
                    yield break;
                }
#endif

                var buildSettingList = managerType.GetMethod(
                    "BuildSettingList",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (buildSettingList == null)
                {
                    yield break;
                }

                EnsureConfigurationManagerTitlePatch(managerType);
#if IL2CPP
                buildSettingList.Invoke(manager, null);
#else
                var managers = Resources.FindObjectsOfTypeAll(managerType);
                for (int i = 0; i < managers.Length; i++)
                {
                    if (managers[i] != null)
                    {
                        buildSettingList.Invoke(managers[i], null);
                    }
                }
#endif
            }
            catch (Exception e)
            {
                Logger.LogDebug("[FontReplace] 刷新 Configuration Manager 设置列表失败: " + e);
            }
        }

        private void SetUi(string id, string name, string description, string category)
        {
            if (_localizedUi.TryGetValue(id, out var attributes))
            {
                attributes.DispName = name;
                attributes.Description = description;
                attributes.Category = category;
            }
        }

        private string ProfileCategory(string localeKey)
        {
            string language = localeKey switch
            {
                ChineseLocaleKey => L("中文", "Chinese", "Китайский", "中国語", "중국어"),
                EnglishLocaleKey => L("英文", "English", "Английский", "英語", "영어"),
                RussianLocaleKey => L("俄文", "Russian", "Русский", "ロシア語", "러시아어"),
                JapaneseLocaleKey => L("日文", "Japanese", "Японский", "日本語", "일본어"),
                KoreanLocaleKey => L("韩文", "Korean", "Корейский", "韓国語", "한국어"),
                _ => localeKey
            };
            return "1. " + language + " " + L("字体", "Font", "шрифт", "フォント", "글꼴");
        }

        private string Category(string id)
        {
            return id switch
            {
                "mod" => "0. " + L("模组", "Mod", "Мод", "Mod", "모드"),
                "exclude" => "3. " + L("GUI 排除", "GUI Exclusions", "Исключения GUI", "GUI除外", "GUI 제외"),
                _ => id
            };
        }

        private string UiText(string id)
        {
            return id switch
            {
                "noFonts" => L("(无任何字体资源)", "(No fonts)", "(Нет шрифтов)", "(フォントなし)", "(글꼴 없음)"),
                "gameDefault" => L("(游戏原版字体)", "(Original game font)", "(Оригинальный шрифт игры)", "(ゲーム標準フォント)", "(게임 기본 글꼴)"),
                "noWestern" => L("(未指定西文字体)", "(No custom Western font)", "(Без латинского шрифта)", "(欧文フォント指定なし)", "(사용자 지정 서양 문자 글꼴 없음)"),
                "refresh" => L("刷新", "Refresh", "Обновить", "更新", "새로고침"),
                "apply" => L("应用", "Apply", "Применить", "適用", "적용"),
                "refreshed" => L("已刷新到: {0} 个字体资源", "Found {0} font(s)", "Найдено шрифтов: {0}", "{0}個のフォントを検出", "글꼴 {0}개 발견"),
                "applying" => L("正在应用字体…", "Applying font…", "Применение шрифта…", "フォントを適用中…", "글꼴 적용 중…"),
                "saved" => L("已保存：", "Saved: ", "Сохранено: ", "保存しました: ", "저장됨: "),
                "loadFailed" => L("加载失败：", "Load failed: ", "Ошибка загрузки: ", "読み込み失敗: ", "불러오기 실패: "),
                _ => id
            };
        }

        private string L(string chinese, string english, string russian, string japanese, string korean)
        {
            return _uiLocaleKey switch
            {
                ChineseLocaleKey => chinese,
                RussianLocaleKey => russian,
                JapaneseLocaleKey => japanese,
                KoreanLocaleKey => korean,
                _ => english
            };
        }
    }
}
