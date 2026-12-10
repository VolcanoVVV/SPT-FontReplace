using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if IL2CPP
using Il2CppInterop.Runtime;
#endif
#if GAME_4_1 || GAME_5_0
using LocalizationManager = EFT.LocalizationManager;
#else
using LocalizationManager = LocaleManagerClass;
#endif

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private const int FontCacheCapacity = 4;
        private long _fontCacheClock;
        private string _activeWesternBundleName = string.Empty;
#if !IL2CPP
        private readonly Dictionary<string, (int InstanceId, long Length, DateTime LastWriteUtc, float BaseScale)> _residentRawFonts =
            new Dictionary<string, (int, long, DateTime, float)>(StringComparer.OrdinalIgnoreCase);
#endif

        private IEnumerator LoadFontAsset(FontWork work, string picked, bool reload, Action<LoadedFont?> onLoaded)
        {
            // Only the font worker loads fonts, including refreshes from F12.
            if (!reload && _loadedFonts.TryGetValue(picked, out var cached) && cached.TmpFont != null)
            {
                cached.LastUsed = ++_fontCacheClock;
                onLoaded(cached);
                yield break;
            }

            var path = ResolveFontPath(picked);
            if (path == null)
            {
                yield break;
            }

            var stamp = new FileInfo(path);
            if (_loadedFonts.TryGetValue(picked, out cached) && cached.TmpFont != null &&
                cached.FileLength == stamp.Length && cached.LastWriteUtc == stamp.LastWriteTimeUtc)
            {
                cached.LastUsed = ++_fontCacheClock;
                onLoaded(cached);
                yield break;
            }

            if (IsRawFontFile(path))
            {
#if IL2CPP
                onLoaded(ReadRawFontAsset(path, picked, stamp));
#else
                onLoaded(TryReuseResidentRawFont(picked, stamp) ?? ReadRawFontAsset(path, picked, stamp));
#endif
                yield break;
            }

            AssetBundle? bundle = null;
            try
            {
#if IL2CPP
                // The synchronous ICall is absent in the current 5.0 player.
                var request = AssetBundle.LoadFromFileAsync(path);
                if (request != null)
                {
                    while (!request.isDone)
                    {
                        yield return null;
                    }

                    bundle = request.assetBundle;
                }
#else
                bundle = AssetBundle.LoadFromFile(path);
#endif
                if (bundle == null)
                {
                    Logger.LogWarning("[FontReplace] 无法打开字体包: " + path);
                    yield break;
                }

                if (IsCurrentFontWork(work))
                {
                    onLoaded(ReadFontAsset(bundle, picked, stamp));
                }
            }
            finally
            {
                if (bundle != null)
                {
                    try
                    {
                        bundle.Unload(false);
                    }
                    catch (Exception e)
                    {
                        Logger.LogWarning("[FontReplace] 释放字体包容器失败 (" + picked + "): " + e);
                    }
                }
            }
        }

        private string? ResolveFontPath(string picked)
        {
            if (!string.Equals(Path.GetFileName(picked), picked, StringComparison.Ordinal) ||
                picked.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0)
            {
                Logger.LogWarning("[FontReplace] 拒绝不安全的字体路径: " + picked);
                return null;
            }

            var fontDir = Path.GetFullPath(Path.Combine(pluginDir, FontDirName));
            var path = Path.GetFullPath(Path.Combine(fontDir, picked));
            var prefix = fontDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            {
                Logger.LogWarning("[FontReplace] 字体文件不存在或路径不合法: " + path);
                return null;
            }

            return path;
        }

        private LoadedFont? ReadFontAsset(AssetBundle bundle, string picked, FileInfo stamp)
        {
            string expectedAssetName = Path.GetFileNameWithoutExtension(picked);
#if IL2CPP
            var asset = bundle.LoadAsset(expectedAssetName, Il2CppType.Of<TMP_FontAsset>())?.TryCast<TMP_FontAsset>();
            if (asset == null)
            {
                var assets = bundle.LoadAllAssets(Il2CppType.Of<TMP_FontAsset>());
                if (assets == null || assets.Length == 0)
                {
                    Logger.LogError("[FontReplace] AssetBundle 中未找到 TMP_FontAsset: " + picked);
                    return null;
                }

                asset = assets[0]?.TryCast<TMP_FontAsset>();
                if (asset == null)
                {
                    Logger.LogError("[FontReplace] AssetBundle 中的字体资产类型无效: " + picked);
                    return null;
                }
            }

            if (!HasRenderableFontResources(asset))
            {
                var source = asset.sourceFontFile;
                if (source == null)
                {
                    Logger.LogError("[FontReplace] 字体包缺少可用的 TMP 图集或材质，也没有可用于重建的源字体: " + picked);
                    return null;
                }

                var rebuilt = TMP_FontAsset.CreateFontAsset(source);
                if (rebuilt == null)
                {
                    Logger.LogError("[FontReplace] 无法从源字体重建 TMP 字体: " + picked);
                    return null;
                }

                if (!HasRenderableFontResources(rebuilt))
                {
                    UnityEngine.Object.Destroy(rebuilt);
                    Logger.LogError("[FontReplace] 重建的 TMP 字体缺少可用的图集或材质: " + picked);
                    return null;
                }

                rebuilt.name = asset.name;
                asset = rebuilt;
                Logger.LogInfo("[FontReplace] 已从源字体重建兼容 5.0 的 TMP 图集和材质: " + picked);
            }
#else
            var asset = bundle.LoadAsset<TMP_FontAsset>(expectedAssetName);
            if (asset == null)
            {
                var assets = bundle.LoadAllAssets<TMP_FontAsset>();
                if (assets == null || assets.Length == 0)
                {
                    Logger.LogError("[FontReplace] AssetBundle 中未找到 TMP_FontAsset: " + picked);
                    return null;
                }

                asset = assets[0];
            }
#endif

            var sourceFont = asset.sourceFontFile;
            if (sourceFont == null)
            {
                Logger.LogWarning("[FontReplace] 字体包没有 sourceFontFile；TMP 可用，但旧版 Unity UI.Text 无法使用该字体。");
            }

            return RegisterLoadedFont(picked, stamp, asset, sourceFont, "AssetBundle");
        }

        private LoadedFont RegisterLoadedFont(string picked, FileInfo stamp, TMP_FontAsset asset, Font? sourceFont, string sourceKind)
        {
            var loaded = new LoadedFont
            {
                TmpFont = asset,
                UnityFont = sourceFont,
                BaseScale = asset.faceInfo.scale,
                FileLength = stamp.Length,
                LastWriteUtc = stamp.LastWriteTimeUtc
            };

            Logger.LogInfo(
                "[FontReplace] 已加载字体资源: source=" + sourceKind +
                ", file=" + picked +
                ", asset=" + asset.name +
                ", family=" + asset.faceInfo.familyName +
                ", style=" + asset.faceInfo.styleName +
                ", atlas=" + asset.atlasPopulationMode);

            return loaded;
        }

        private void CommitFontCache(string picked, LoadedFont loaded)
        {
            loaded.LastUsed = ++_fontCacheClock;
            _loadedFonts[picked] = loaded;
#if !IL2CPP
            if (IsRawFontFile(picked))
            {
                _residentRawFonts[picked] = (loaded.TmpFont.GetInstanceID(), loaded.FileLength, loaded.LastWriteUtc, loaded.BaseScale);
            }
#endif
            TrimFontCache(picked);
        }

#if !IL2CPP
        private LoadedFont? TryReuseResidentRawFont(string picked, FileInfo stamp)
        {
            if (!_residentRawFonts.TryGetValue(picked, out var previous) ||
                previous.Length != stamp.Length || previous.LastWriteUtc != stamp.LastWriteTimeUtc)
            {
                return null;
            }

            // Unity may still own an evicted atlas through inactive text and submeshes.
            // Resolve the existing asset without holding a managed reference that keeps it alive.
            var asset = Resources.InstanceIDToObject(previous.InstanceId) as TMP_FontAsset;
            if (asset == null || !HasRenderableFontResources(asset))
            {
                _residentRawFonts.Remove(picked);
                return null;
            }

            return new LoadedFont
            {
                TmpFont = asset,
                BaseScale = previous.BaseScale,
                FileLength = previous.Length,
                LastWriteUtc = previous.LastWriteUtc
            };
        }
#endif

        private void TrimFontCache(string loadedBundle)
        {
            if (_loadedFonts.Count <= FontCacheCapacity)
            {
                return;
            }

            string? oldestBundle = null;
            long oldest = long.MaxValue;
            foreach (var pair in _loadedFonts)
            {
                if (!string.Equals(pair.Key, loadedBundle, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(pair.Key, _activeBundleName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(pair.Key, _activeWesternBundleName, StringComparison.OrdinalIgnoreCase) &&
                    pair.Value.LastUsed < oldest)
                {
                    oldestBundle = pair.Key;
                    oldest = pair.Value.LastUsed;
                }
            }

            // Drop our cache reference. Scene objects can still own the font and atlas.
            if (oldestBundle != null)
            {
                _loadedFonts.Remove(oldestBundle);
            }
        }

        private static bool HasRenderableFontResources(TMP_FontAsset asset)
        {
            var atlases = asset.atlasTextures;
            var material = asset.material;
            var shader = material != null ? material.shader : null;
            return atlases != null && atlases.Length > 0 && atlases[0] != null &&
                material != null && shader != null && shader.isSupported &&
                material.mainTexture == atlases[0];
        }

        private bool ApplyFontScaleToAsset()
        {
            if (_replacementFontAsset == null ||
                !_fontProfiles.TryGetValue(_activeLocaleKey, out var profile) ||
                _activeLoadedFont == null)
            {
                return false;
            }

            var scaledFont = _activeLoadedFont.TmpFont;
            var faceInfo = scaledFont.faceInfo;
            var scale = _activeLoadedFont.BaseScale * profile.Scale.Value;
            if (faceInfo.scale == scale || float.IsNaN(scale) || float.IsInfinity(scale))
            {
                return false;
            }

            faceInfo.scale = scale;
            scaledFont.faceInfo = faceInfo;
            return true;
        }

        private void RegisterLocaleListener()
        {
            var localeManager = LocaleManagerCompat.GetInstance(Logger);
            if (localeManager == null)
            {
                Logger.LogWarning("[FontReplace] LocaleManager 尚未就绪；将在场景加载时重试。");
                _currentLocaleRaw = LocaleFromSystemLanguage(Application.systemLanguage);
                _currentLocaleKey = NormalizeLocaleKey(_currentLocaleRaw);
                ApplyConfigUiLocalization(_currentLocaleKey);
                return;
            }

            var unsubscribe = LocaleManagerCompat.TrySubscribeLocaleUpdate(localeManager, OnLocaleUpdated, Logger);
            _hasLocaleListener = unsubscribe != null;
            _unsubscribeLocaleUpdate = unsubscribe ?? delegate { };
            ObserveLocale(localeManager, "initial");
        }

        private void RegisterSceneListener()
        {
#if IL2CPP
            System.Action<Scene, LoadSceneMode> callback = OnSceneLoaded;
            _sceneLoadedHandler = callback;
            SceneManager.add_sceneLoaded(_sceneLoadedHandler);
#else
            SceneManager.sceneLoaded += OnSceneLoaded;
#endif
            _sceneListenerRegistered = true;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            PruneOriginalFontCaches();

            var localeManager = LocaleManagerCompat.GetInstance(Logger);
            if (localeManager != null)
            {
                if (!_hasLocaleListener)
                {
                    var unsubscribe = LocaleManagerCompat.TrySubscribeLocaleUpdate(localeManager, OnLocaleUpdated, Logger);
                    _hasLocaleListener = unsubscribe != null;
                    _unsubscribeLocaleUpdate = unsubscribe ?? delegate { };
                }

                ObserveLocale(localeManager, "sceneLoaded");
            }
            else if (_isLocaleFontActive)
            {
                QueueFontRefresh("sceneLoaded");
            }
        }

        private void OnLocaleUpdated()
        {
            var localeManager = LocaleManagerCompat.GetInstance(Logger);
            if (localeManager != null)
            {
                ObserveLocale(localeManager, "localeUpdated");
            }
        }

        private void ObserveLocale(LocalizationManager localeManager, string reason)
        {
            _currentLocaleRaw = LocaleManagerCompat.GetCurrentLanguage(localeManager);
            _currentLocaleKey = NormalizeLocaleKey(_currentLocaleRaw);
            QueueFontRefresh(reason);
        }

        private bool SetActiveFont(LocalizationManager? localeManager, string rawLocale, string picked, LoadedFont? loaded,
            string westernName, LoadedFont? western, bool useOriginalEnglish)
        {
            var previousReplacement = _replacementFontAsset;
            bool changed = !_isLocaleFontActive || _activeLoadedFont?.TmpFont != loaded?.TmpFont ||
                !string.Equals(_activeLocaleRaw, rawLocale, StringComparison.OrdinalIgnoreCase);
            _activeLoadedFont = loaded;
            _replacementUnityFont = loaded?.UnityFont;
            _activeLocaleRaw = rawLocale;
            _activeLocaleKey = NormalizeLocaleKey(rawLocale);
            _activeBundleName = loaded != null ? picked : string.Empty;
            _activeWesternBundleName = western != null ? westernName : string.Empty;

            if (changed && localeManager != null && loaded != null)
            {
                ConfigureFallbacks(localeManager, rawLocale, loaded.TmpFont);
            }

            var english = useOriginalEnglish && localeManager != null
                ? LocaleManagerCompat.TryGetLocaleFont(localeManager, EnglishLocaleKey)
                : null;
            var languageFont = loaded?.TmpFont;
            _replacementFontAsset = GetMixedFont(english, useOriginalEnglish, western?.WesternGlyphs, languageFont);
            _isLocaleFontActive = _replacementFontAsset != null;

            bool scaled = ApplyFontScaleToAsset();
            return scaled || (changed && previousReplacement == _replacementFontAsset);
        }

        private void ClearActiveFont()
        {
            _isLocaleFontActive = false;
            _activeLoadedFont = null;
            _replacementFontAsset = null;
            _replacementUnityFont = null;
            _activeLocaleKey = string.Empty;
            _activeLocaleRaw = string.Empty;
            _activeBundleName = string.Empty;
            _activeWesternBundleName = string.Empty;
            ClearMixedFont();
        }

        private void ConfigureFallbacks(LocalizationManager localeManager, string rawLocale, TMP_FontAsset fontAsset)
        {
#if IL2CPP
            if (fontAsset.fallbackFontAssetTable == null)
            {
                fontAsset.fallbackFontAssetTable = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
            }

            var fallbacks = fontAsset.fallbackFontAssetTable;
            var existing = new HashSet<int>();
            for (int i = 0; i < fallbacks.Count; i++)
            {
                var fallback = fallbacks[i];
                if (fallback != null)
                {
                    existing.Add(fallback.GetInstanceID());
                }
            }
#else
            if (fontAsset.fallbackFontAssetTable == null)
            {
                fontAsset.fallbackFontAssetTable = new List<TMP_FontAsset>();
            }

            var fallbacks = fontAsset.fallbackFontAssetTable;
            var existing = new HashSet<int>();
            foreach (var fallback in fallbacks)
            {
                if (fallback != null)
                {
                    existing.Add(fallback.GetInstanceID());
                }
            }
#endif

            AddFallback(LocaleManagerCompat.TryGetLocaleFont(localeManager, rawLocale));
            AddFallback(LocaleManagerCompat.TryGetLocaleFont(localeManager, EnglishLocaleKey));
            AddFallback(LocaleManagerCompat.TryGetLocaleFont(localeManager, RussianLocaleKey));

            void AddFallback(TMP_FontAsset? fallback)
            {
                if (fallback != null && fallback != fontAsset && existing.Add(fallback.GetInstanceID()))
                {
                    fallbacks.Add(fallback);
                }
            }
        }

        private static string NormalizeLocaleKey(string? locale)
        {
            string value = (locale ?? string.Empty).Trim().Replace('_', '-').ToLowerInvariant();
            if (value == "ch" || value == "cn" || value == "zh" || value.StartsWith("zh-", StringComparison.Ordinal))
            {
                return ChineseLocaleKey;
            }
            if (value == "en" || value.StartsWith("en-", StringComparison.Ordinal))
            {
                return EnglishLocaleKey;
            }
            if (value == "ru" || value.StartsWith("ru-", StringComparison.Ordinal))
            {
                return RussianLocaleKey;
            }
            if (value == "jp" || value == "ja" || value.StartsWith("ja-", StringComparison.Ordinal))
            {
                return JapaneseLocaleKey;
            }
            if (value == "kr" || value == "ko" || value.StartsWith("ko-", StringComparison.Ordinal))
            {
                return KoreanLocaleKey;
            }

            // Keep separate game profiles for locales such as es and es-mx.
            foreach (string part in value.Split('-'))
            {
                if (part.Length == 0 || part.Length > 8)
                {
                    return string.Empty;
                }
                foreach (char character in part)
                {
                    if ((character < 'a' || character > 'z') && (character < '0' || character > '9'))
                    {
                        return string.Empty;
                    }
                }
            }
            return value;
        }

        private static string LocaleFromSystemLanguage(SystemLanguage language)
        {
            return language switch
            {
                SystemLanguage.Chinese => ChineseLocaleKey,
                SystemLanguage.ChineseSimplified => ChineseLocaleKey,
                SystemLanguage.ChineseTraditional => ChineseLocaleKey,
                SystemLanguage.Russian => RussianLocaleKey,
                SystemLanguage.Japanese => JapaneseLocaleKey,
                SystemLanguage.Korean => KoreanLocaleKey,
                _ => EnglishLocaleKey
            };
        }
    }
}
