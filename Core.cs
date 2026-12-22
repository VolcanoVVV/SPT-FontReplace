using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if IL2CPP
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine.Events;
using BaseUnityPlugin = BepInEx.Unity.IL2CPP.BasePlugin;
#endif

namespace FontReplace
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public partial class FontReplacePlugin : BaseUnityPlugin
    {
        private const string PluginGuid = "com.volcano.fontreplacer";
        private const string LegacyPluginGuid = "hiddenhiragi.Volcano.fontreplace";
        private const string PluginName = "Volcano Font Replacer";
        private const string PluginVersion = "1.4.10";

        private const string ChineseLocaleKey = "ch";
        private const string EnglishLocaleKey = "en";
        private const string RussianLocaleKey = "ru";
        private const string JapaneseLocaleKey = "jp";
        private const string KoreanLocaleKey = "kr";

        private const string ModSection = "0. 模组";
        private const string ChineseFontSection = "1. 中文字体";
        private const string EnglishFontSection = "1. 英文字体";
        private const string RussianFontSection = "1. 俄文字体";
        private const string JapaneseFontSection = "1. 日文字体";
        private const string KoreanFontSection = "1. 韩文字体";
        private const string ExclusionSection = "3. GUI 排除";
        private const string DefaultBundleName = "";
        private const string FontDirName = "Font";
        private const float FontHintMinHeight = 18f;

        public static readonly string dllPath = Assembly.GetExecutingAssembly().Location;
        public static readonly string pluginDir = Path.GetDirectoryName(dllPath) ?? AppDomain.CurrentDomain.BaseDirectory;

        private TMP_FontAsset? _replacementFontAsset;
        private Font? _replacementUnityFont;
        private string _currentLocaleKey = string.Empty;
        private string _currentLocaleRaw = string.Empty;
        private string _activeLocaleKey = string.Empty;
        private string _activeLocaleRaw = string.Empty;
        private string _activeBundleName = string.Empty;

        private Action _unsubscribeLocaleUpdate = delegate { };
        private bool _hasLocaleListener;
        private bool _sceneListenerRegistered;

        private readonly List<string> _fontBundleNames = new List<string>();
        private readonly Dictionary<ConfigEntryBase, int> _selectedFontIndices = new Dictionary<ConfigEntryBase, int>();
        private readonly HashSet<ConfigEntryBase> _forceReloadEntries = new HashSet<ConfigEntryBase>();
        private bool _fontListLoaded;
        private string _fontUiHint = string.Empty;
        private float _fontUiHintUntil;
        private GUIStyle? _fontHintStyle;

        private ConfigEntry<bool> _modEnabled = null!;
        private ConfigEntry<bool> _excludeVolcanoSubtitle = null!;
        private ConfigEntry<bool> _excludeConfiguredModGui = null!;
        private ConfigEntry<string> _excludedGuiRootNames = null!;
        private ConfigEntry<string> _excludedAssemblyKeywords = null!;

        private sealed class LanguageFontProfile
        {
            public string LocaleKey = string.Empty;
            public ConfigEntry<string> Bundle = null!;
            public ConfigEntry<string> WesternBundle = null!;
            public ConfigEntry<bool> UseOriginalEnglish = null!;
            public ConfigEntry<float> Scale = null!;
        }

        private readonly Dictionary<string, LanguageFontProfile> _fontProfiles =
            new Dictionary<string, LanguageFontProfile>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<ConfigEntryBase, LanguageFontProfile> _profileByEntry =
            new Dictionary<ConfigEntryBase, LanguageFontProfile>();

        private sealed class LoadedFont
        {
            public TMP_FontAsset TmpFont = null!;
            public TMP_FontAsset? WesternGlyphs;
            public Font? UnityFont;
            public float BaseScale;
            public long FileLength;
            public DateTime LastWriteUtc;
            public long LastUsed;
        }

        private readonly Dictionary<string, LoadedFont> _loadedFonts =
            new Dictionary<string, LoadedFont>(StringComparer.OrdinalIgnoreCase);
        private LoadedFont? _activeLoadedFont;

        private sealed class OriginalTmpFontRecord
        {
            public TMP_Text Text = null!;
            public TMP_FontAsset Font = null!;
            public TMP_FontAsset Applied = null!;
            public Material? OriginalMaterial;
            public Material? MixedMaterialReference;
        }

        private sealed class OriginalUiFontRecord
        {
            public Text Text = null!;
            public Font Font = null!;
            public Font Applied = null!;
        }

        private readonly Dictionary<int, OriginalTmpFontRecord> _originalTmpFonts =
            new Dictionary<int, OriginalTmpFontRecord>();
        private readonly Dictionary<int, OriginalUiFontRecord> _originalUnityFonts =
            new Dictionary<int, OriginalUiFontRecord>();
        private static FontReplacePlugin? s_instance;

        private Harmony? _harmony;
        private bool _textMonitorPatched;
        private bool _flushScheduled;
        private readonly HashSet<TMP_Text> _dirtyTmpTexts = new HashSet<TMP_Text>();
        private readonly HashSet<Text> _dirtyUiTexts = new HashSet<Text>();
        private static readonly WaitForEndOfFrame WaitEndOfFrame = new WaitForEndOfFrame();

#if IL2CPP
        private RuntimeHost? _runtimeHost;
        private ManualLogSource Logger => Log;
        private UnityAction<Scene, LoadSceneMode>? _sceneLoadedHandler;
#endif
        private bool _initialized;
        private bool _shuttingDown;

        private bool _configManagerRefreshPending;
        private bool _isLocaleFontActive;
        private string _uiLocaleKey = EnglishLocaleKey;

        private readonly HashSet<string> _customExcludedRootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _customExcludedAssemblyKeywords = new List<string>();
        private readonly Dictionary<Type, bool> _excludedComponentTypeCache = new Dictionary<Type, bool>();

#if IL2CPP
        public override void Load()
        {
            _runtimeHost = AddComponent<RuntimeHost>();
            Initialize();
        }

        public override bool Unload()
        {
            Shutdown();
            if (_runtimeHost != null)
            {
                UnityEngine.Object.Destroy(_runtimeHost);
                _runtimeHost = null;
            }

            return true;
        }

        private void StartCoroutine(IEnumerator coroutine)
        {
            if (_runtimeHost == null)
            {
                throw new InvalidOperationException("FontReplace IL2CPP runtime host is not available.");
            }

            _runtimeHost.StartCoroutine(coroutine);
        }

        private sealed class RuntimeHost : MonoBehaviour
        {
            private void OnDestroy()
            {
                s_instance?.Shutdown();
            }
        }
#else
        private void Awake()
        {
            Initialize();
        }

        private void OnDestroy()
        {
            Shutdown();
        }
#endif

        private void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            s_instance = this;

            InitConfig();
            RegisterLocaleListener();
            RegisterSceneListener();

            if (_modEnabled.Value)
            {
                SetupTextMonitoring();
            }
        }

        private void Shutdown()
        {
            if (!_initialized || _shuttingDown)
            {
                return;
            }

            _shuttingDown = true;
            if (_hasLocaleListener)
            {
                _unsubscribeLocaleUpdate();
                _hasLocaleListener = false;
            }

            if (_sceneListenerRegistered)
            {
#if IL2CPP
                if (_sceneLoadedHandler != null)
                {
                    SceneManager.remove_sceneLoaded(_sceneLoadedHandler);
                    _sceneLoadedHandler = null;
                }
#else
                SceneManager.sceneLoaded -= OnSceneLoaded;
#endif
                _sceneListenerRegistered = false;
            }

            try
            {
                ClearActiveFont();
                RestoreOriginalFonts();
            }
            catch (Exception e)
            {
                Logger.LogDebug("[FontReplace] 插件卸载时恢复字体失败: " + e);
            }

            UnsubscribeConfigEvents();
            TeardownTextMonitoring();
            _configTitleHarmony?.UnpatchSelf();
#if !IL2CPP
            _monoRawFontHarmony?.UnpatchSelf();
#endif
            s_instance = null;
            _initialized = false;
        }
    }
}
