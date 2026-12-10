using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private const int MaxTextsPerFrame = 128;
        private const double TextBudgetMilliseconds = 2;
        private string? _pendingFontReason;
        private FontWork? _pendingFontSelection;
        private bool _fontWorkerRunning;
        private bool _savingFontSelection;
        private int _fontWorkVersion;

        // These game locale profiles use a non-Latin script for the main UI.
        private static bool SupportsSeparateWesternFont(string localeKey) =>
            localeKey == "ch" || localeKey == "jp" || localeKey == "kr" || localeKey == "ru" || localeKey == "th";

        private sealed class FontWork
        {
            public FontWork(string reason) => Reason = reason;

            public readonly string Reason;
            public LanguageFontProfile? Selection;
            public string Bundle = string.Empty;
            public string WesternBundle = string.Empty;
            public bool Reload;
            public bool WesternSelection;
            public int Version;
            public string RawLocale = string.Empty;
            public LoadedFont? Font;
            public LoadedFont? WesternFont;
            public bool ChangedActiveFont;
            public bool RestoreOnly;
            public bool InvalidateLayout;
        }

        private void QueueFontRefresh(string reason, bool cancelCurrent = false)
        {
            if (cancelCurrent)
            {
                _fontWorkVersion++;
                _pendingFontSelection = null;
            }

            if (reason != "scaleChanged" || _pendingFontReason == null)
            {
                _pendingFontReason = reason;
            }
            StartFontWorker();
        }

        private void QueueFontSelection(LanguageFontProfile profile, string picked, bool reload, bool western = false)
        {
            if (western && !SupportsSeparateWesternFont(profile.LocaleKey))
            {
                return;
            }

            _fontWorkVersion++;
            _pendingFontSelection = new FontWork("ui")
            {
                Selection = profile,
                Bundle = western ? string.Empty : picked,
                WesternBundle = western ? picked : string.Empty,
                Reload = reload,
                WesternSelection = western
            };
            ShowFontUiHint(UiText("applying"), 4f);
            StartFontWorker();
        }

        private void StartFontWorker()
        {
            if (!_fontWorkerRunning && !_shuttingDown)
            {
                _fontWorkerRunning = true;
                StartCoroutine(DrainFontWork());
            }
        }

        private IEnumerator DrainFontWork()
        {
            try
            {
                // Exit OnGUI/config callbacks before loading or assigning any native UI resource.
                yield return null;
                while (!_shuttingDown && (_pendingFontSelection != null || _pendingFontReason != null))
                {
                    var work = _pendingFontSelection ?? new FontWork(_pendingFontReason!);
                    _pendingFontSelection = null;
                    _pendingFontReason = null;
                    work.Version = _fontWorkVersion;
                    work.RawLocale = _currentLocaleRaw;

                    var steps = ExecuteFontWork(work);
                    try
                    {
                        while (TryAdvanceFontWork(work, steps))
                        {
                            yield return steps.Current;
                        }
                    }
                    finally
                    {
                        (steps as IDisposable)?.Dispose();
                    }
                }
            }
            finally
            {
                _fontWorkerRunning = false;
            }
        }

        private bool TryAdvanceFontWork(FontWork work, IEnumerator steps)
        {
            try
            {
                return steps.MoveNext();
            }
            catch (Exception e)
            {
                Logger.LogError("[FontReplace] 字体操作失败 (" + work.Reason + ", bundle=" + work.Bundle + "): " + e);
                if (work.Selection != null && IsCurrentFontWork(work))
                {
                    ShowFontUiHint(UiText("loadFailed") + (work.WesternSelection ? work.WesternBundle : work.Bundle), 4f);
                    if (work.ChangedActiveFont)
                    {
                        _pendingFontReason = "rollback";
                    }
                }
                else if (work.ChangedActiveFont && !work.RestoreOnly && IsCurrentFontWork(work))
                {
                    _pendingFontSelection = new FontWork("recover") { RestoreOnly = true };
                }

                return false;
            }
        }

        private bool IsCurrentFontWork(FontWork work)
        {
            return !_shuttingDown && work.Version == _fontWorkVersion &&
                string.Equals(work.RawLocale, _currentLocaleRaw, StringComparison.OrdinalIgnoreCase);
        }

        private IEnumerator ExecuteFontWork(FontWork work)
        {
            var localeKey = NormalizeLocaleKey(work.RawLocale);
            ApplyConfigUiLocalization(localeKey);
            _fontProfiles.TryGetValue(localeKey, out var profile);
            if (work.Selection != null && work.Selection != profile)
            {
                ShowFontUiHint(UiText("loadFailed") + (work.WesternSelection ? work.WesternBundle : work.Bundle), 4f);
                _pendingFontReason ??= "localeUpdated";
                yield break;
            }

            work.Bundle = (work.Selection != null && !work.WesternSelection ? work.Bundle : profile?.Bundle.Value ?? string.Empty).Trim();
            work.WesternBundle = SupportsSeparateWesternFont(localeKey)
                ? (work.Selection != null && work.WesternSelection ? work.WesternBundle : profile?.WesternBundle.Value ?? string.Empty).Trim()
                : string.Empty;
            bool enabled = _modEnabled.Value && !work.RestoreOnly;
            bool sharedFile = string.Equals(work.Bundle, work.WesternBundle, StringComparison.OrdinalIgnoreCase);

            for (int slot = 0; slot < 2; slot++)
            {
                bool western = slot == 1;
                bool selected = work.Selection != null && work.WesternSelection == western;
                string picked = western ? work.WesternBundle : work.Bundle;
                if (picked.Length == 0 || (!enabled && !selected))
                {
                    continue;
                }

                LoadedFont? font = western && sharedFile ? work.Font : null;
                if (font == null)
                {
                    bool reload = work.Reload && (selected || sharedFile);
                    var load = LoadFontAsset(work, picked, reload, loaded => font = loaded);
                    try
                    {
                        while (load.MoveNext())
                        {
                            yield return load.Current;
                        }
                    }
                    finally
                    {
                        (load as IDisposable)?.Dispose();
                    }
                }

                if (!IsCurrentFontWork(work))
                {
                    yield break;
                }

                if (western && font != null)
                {
                    var prepare = PrepareWesternFont(font);
                    while (prepare.MoveNext())
                    {
                        yield return prepare.Current;
                        if (!IsCurrentFontWork(work))
                        {
                            yield break;
                        }
                    }
                    if (!HasWesternFont(font))
                    {
                        Logger.LogWarning("[FontReplace] 西文字体缺少可用的西文字形: " + picked);
                        font = null;
                    }
                }

                if (font == null)
                {
                    if (selected)
                    {
                        ShowFontUiHint(UiText("loadFailed") + picked, 4f);
                        yield break;
                    }

                    // Keep a working font for the same locale. Do not carry one into another locale.
                    if (!western && work.Selection == null && _isLocaleFontActive &&
                        string.Equals(_activeLocaleKey, localeKey, StringComparison.OrdinalIgnoreCase) &&
                        work.Reason != "rollback")
                    {
                        yield break;
                    }
                }

                if (western)
                {
                    work.WesternFont = font;
                }
                else
                {
                    work.Font = font;
                }
            }

            if (enabled || work.Selection == null)
            {
                bool originalEnglish = profile?.UseOriginalEnglish.Value == true;
                work.ChangedActiveFont = _isLocaleFontActive || work.Font != null || work.WesternFont != null || originalEnglish;
                if (enabled && (work.Font != null || work.WesternFont != null || originalEnglish))
                {
                    var localeManager = LocaleManagerCompat.GetInstance(Logger);
                    work.InvalidateLayout = SetActiveFont(localeManager, work.RawLocale, work.Bundle, work.Font,
                        work.WesternBundle, work.WesternFont, originalEnglish);
                }
                else
                {
                    ClearActiveFont();
                }

                if (work.ChangedActiveFont || _originalTmpFonts.Count != 0 || _originalUnityFonts.Count != 0)
                {
                    var refresh = RefreshSceneFonts(work);
                    try
                    {
                        while (refresh.MoveNext())
                        {
                            yield return refresh.Current;
                        }
                    }
                    finally
                    {
                        (refresh as IDisposable)?.Dispose();
                    }
                }
            }

            if (!IsCurrentFontWork(work))
            {
                yield break;
            }

            if (work.Selection != null)
            {
                string picked = work.WesternSelection ? work.WesternBundle : work.Bundle;
                var entry = work.WesternSelection ? work.Selection.WesternBundle : work.Selection.Bundle;
                _savingFontSelection = true;
                try
                {
                    entry.Value = picked;
                }
                finally
                {
                    _savingFontSelection = false;
                }

                ShowFontUiHint(UiText("saved") + (picked.Length == 0 ? UiText(work.WesternSelection ? "noWestern" : "gameDefault") : picked));
            }

            if (work.Font != null)
            {
                // A failed or superseded reload must leave the last working instance in the cache.
                CommitFontCache(work.Bundle, work.Font);
            }
            if (work.WesternFont != null && (!sharedFile || work.Font == null))
            {
                CommitFontCache(work.WesternBundle, work.WesternFont);
            }

            if (enabled && _isLocaleFontActive)
            {
                Logger.LogInfo("[FontReplace] 已应用语言字体: locale=" + work.RawLocale + ", bundle=" + work.Bundle +
                    ", western=" + (work.WesternFont != null ? work.WesternBundle : string.Empty));
            }
            else if (work.ChangedActiveFont)
            {
                Logger.LogInfo("[FontReplace] 已恢复游戏原版字体 (" + work.Reason + ")");
            }
        }

        private IEnumerator RefreshSceneFonts(FontWork work)
        {
            var clock = Stopwatch.StartNew();
            int processed = 0;
            int updated = 0;
            if (work.Reason == "scaleChanged")
            {
                if (!work.InvalidateLayout)
                {
                    yield break;
                }

                var tracked = new List<OriginalTmpFontRecord>(_originalTmpFonts.Values);
                for (int i = 0; i < tracked.Count && IsCurrentFontWork(work); i++)
                {
                    var record = tracked[i];
                    var text = record.Text;
                    if (IsReadySceneText(text) && text.font == record.Applied)
                    {
                        text.havePropertiesChanged = true;
                    }

                    if (++processed >= MaxTextsPerFrame || clock.Elapsed.TotalMilliseconds >= TextBudgetMilliseconds)
                    {
                        yield return null;
                        processed = 0;
                        clock.Restart();
                    }
                }

                yield break;
            }

            var tmp = _isLocaleFontActive
                ? UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                : _originalTmpFonts.Values.Select(record => record.Text).ToArray();
            for (int i = 0; i < tmp.Length && IsCurrentFontWork(work); i++)
            {
                if (ProcessTmpText(tmp[i], work.InvalidateLayout))
                {
                    updated++;
                }

                if (++processed >= MaxTextsPerFrame || clock.Elapsed.TotalMilliseconds >= TextBudgetMilliseconds)
                {
                    yield return null;
                    processed = 0;
                    clock.Restart();
                }
            }

            if (!IsCurrentFontWork(work))
            {
                yield break;
            }

            if (_replacementUnityFont != null || _originalUnityFonts.Count != 0)
            {
                var ui = _replacementUnityFont != null
                    ? UnityEngine.Object.FindObjectsByType<Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    : _originalUnityFonts.Values.Select(record => record.Text).ToArray();
                for (int i = 0; i < ui.Length && IsCurrentFontWork(work); i++)
                {
                    if (ProcessUiText(ui[i]))
                    {
                        updated++;
                    }

                    if (++processed >= MaxTextsPerFrame || clock.Elapsed.TotalMilliseconds >= TextBudgetMilliseconds)
                    {
                        yield return null;
                        processed = 0;
                        clock.Restart();
                    }
                }
            }

            if (IsCurrentFontWork(work))
            {
                PruneOriginalFontCaches();
                Logger.LogInfo("[FontReplace] 已刷新场景文本数量=" + updated + " (" + work.Reason + ")");
            }
        }

        private static bool IsReadySceneText(Behaviour? text)
        {
            return IsLoadedSceneText(text) && text!.isActiveAndEnabled;
        }

        private static bool IsLoadedSceneText(Behaviour? text)
        {
            if (text == null)
            {
                return false;
            }

            var scene = text.gameObject.scene;
            return scene.IsValid() && scene.isLoaded;
        }
    }
}
