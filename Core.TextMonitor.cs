using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TMPro;
using UnityEngine.UI;

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private void SetupTextMonitoring()
        {
            if (_textMonitorPatched)
            {
                return;
            }

            try
            {
                if (_harmony == null)
                {
                    _harmony = new Harmony(PluginGuid);
                }

                var tmpPostfix = new HarmonyMethod(AccessTools.Method(typeof(FontReplacePlugin), nameof(OnTmpTextDirty)));
                var uiPostfix = new HarmonyMethod(AccessTools.Method(typeof(FontReplacePlugin), nameof(OnUiTextDirty)));

                var patched = new HashSet<MethodInfo>();

                // TMP：text setter（TextMeshProUGUI/TextMeshPro 均未重写 setter，补基类一处即可覆盖全部 TMP 文本）
                PatchOnce(AccessTools.PropertySetter(typeof(TMP_Text), "text"), tmpPostfix, patched);

                // TMP：OnEnable（对象池复用 / 重新激活时兜底，替代旧轮询的“补漏”角色）
                PatchOnce(AccessTools.Method(typeof(TextMeshProUGUI), "OnEnable"), tmpPostfix, patched);
                PatchOnce(AccessTools.Method(typeof(TextMeshPro), "OnEnable"), tmpPostfix, patched);

                // UnityEngine.UI.Text：text setter + OnEnable
                PatchOnce(AccessTools.PropertySetter(typeof(Text), "text"), uiPostfix, patched);
                PatchOnce(AccessTools.Method(typeof(Text), "OnEnable"), uiPostfix, patched);

                _textMonitorPatched = patched.Count > 0;

                if (_textMonitorPatched)
                {
                    Logger.LogInfo("[FontReplace] 已通过 Harmony 监听动态文本，共 patch " + patched.Count + " 个方法。");
                }
                else
                {
                    Logger.LogWarning("[FontReplace] 未能 patch 任何文本方法，运行时新建文本可能无法自动替换字体。");
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("[FontReplace] Harmony 监听文本变化失败: " + e);
                try
                {
                    _harmony?.UnpatchSelf();
                }
                catch
                {
                    // 保留原始异常日志。
                }
                _textMonitorPatched = false;
            }
        }

        private void PatchOnce(MethodInfo? target, HarmonyMethod postfix, HashSet<MethodInfo> patched)
        {
            if (target == null || postfix == null || patched.Contains(target))
            {
                return;
            }

            _harmony!.Patch(target, postfix: postfix);
            patched.Add(target);
        }

        private void TeardownTextMonitoring()
        {
            try
            {
                if (_textMonitorPatched && _harmony != null)
                {
                    _harmony.UnpatchSelf();
                }
            }
            catch
            {
                // 忽略
            }
            finally
            {
                _textMonitorPatched = false;
            }

            _dirtyTmpTexts.Clear();
            _dirtyUiTexts.Clear();
            _flushScheduled = false;
        }

        // ===== Harmony postfix（必须为静态方法，通过 s_instance 转回插件实例）=====

        private static void OnTmpTextDirty(TMP_Text __instance)
        {
            var p = s_instance;
            if (p != null)
            {
                p.MarkTmpTextDirty(__instance);
            }
        }

        private static void OnUiTextDirty(Text __instance)
        {
            var p = s_instance;
            if (p != null)
            {
                p.MarkUiTextDirty(__instance);
            }
        }

        // ===== 脏标记 + 帧末批量处理（避免页面切换时单帧内大量同步重建导致卡顿）=====

        private bool ShouldMonitorTexts()
        {
            if (!_modEnabled.Value)
            {
                return false;
            }

            return _isLocaleFontActive && _replacementFontAsset != null;
        }

        private void MarkTmpTextDirty(TMP_Text text)
        {
            if (_shuttingDown || (!ShouldMonitorTexts() && _originalTmpFonts.Count == 0))
            {
                return;
            }

            if (text != null && _dirtyTmpTexts.Add(text))
            {
                ScheduleDirtyFlush();
            }
        }

        private void MarkUiTextDirty(Text text)
        {
            if (_shuttingDown || ((!ShouldMonitorTexts() || _replacementUnityFont == null) && _originalUnityFonts.Count == 0))
            {
                return;
            }

            if (text != null && _dirtyUiTexts.Add(text))
            {
                ScheduleDirtyFlush();
            }
        }

        private void ScheduleDirtyFlush()
        {
            if (_flushScheduled)
            {
                return;
            }

            _flushScheduled = true;
            StartCoroutine(FlushDirtyTextsAtEndOfFrame());
        }

        private IEnumerator FlushDirtyTextsAtEndOfFrame()
        {
            // 同一帧内的所有文本变化合并为帧末一次处理
            yield return WaitEndOfFrame;
            try
            {
                var clock = Stopwatch.StartNew();
                int processed = 0;
                while (!_shuttingDown && (_dirtyTmpTexts.Count != 0 || _dirtyUiTexts.Count != 0))
                {
                    if (!ShouldMonitorTexts() && _originalTmpFonts.Count == 0 && _originalUnityFonts.Count == 0)
                    {
                        _dirtyTmpTexts.Clear();
                        _dirtyUiTexts.Clear();
                        yield break;
                    }

                    var tmp = new List<TMP_Text>(_dirtyTmpTexts);
                    var ui = new List<Text>(_dirtyUiTexts);
                    _dirtyTmpTexts.Clear();
                    _dirtyUiTexts.Clear();

                    foreach (var text in tmp)
                    {
                        if (_shuttingDown) yield break;
                        ProcessTmpText(text);
                        if (++processed >= MaxTextsPerFrame || clock.Elapsed.TotalMilliseconds >= TextBudgetMilliseconds)
                        {
                            yield return null;
                            clock.Restart();
                            processed = 0;
                        }
                    }

                    foreach (var text in ui)
                    {
                        if (_shuttingDown) yield break;
                        ProcessUiText(text);
                        if (++processed >= MaxTextsPerFrame || clock.Elapsed.TotalMilliseconds >= TextBudgetMilliseconds)
                        {
                            yield return null;
                            clock.Restart();
                            processed = 0;
                        }
                    }
                }
            }
            finally
            {
                _flushScheduled = false;
            }
        }

        private bool ProcessTmpText(TMP_Text text, bool invalidateLayout = false)
        {
            if (!IsLoadedSceneText(text))
            {
                return false;
            }

            if (!ShouldMonitorTexts())
            {
                return RestoreOriginalFontIfTracked(text);
            }

            if (!text.isActiveAndEnabled)
            {
                return false;
            }

            if (IsExcludedFontScope(text.transform))
            {
                return RestoreOriginalFontIfTracked(text);
            }

            var current = text.font;
            var currentMaterial = text.fontSharedMaterial;
            if (current == null || currentMaterial == null)
            {
                return false;
            }

            int id = text.GetInstanceID();
            var target = _replacementFontAsset;
            bool mixed = target != null && target == _mixedFont;
            _originalTmpFonts.TryGetValue(id, out var tracked);
            bool hasOverride = tracked != null && tracked.Text == text && tracked.Applied == current;
            if (mixed)
            {
                var original = hasOverride && tracked!.Font != null ? tracked.Font : current;
                target = GetMixedFontWithSpacing(target!, original);
            }

            if (target != null && current != target)
            {
                text.font = target;
                if (tracked != null)
                {
                    ReleaseMixedMaterial(tracked, text);
                }

                if (!hasOverride)
                {
                    tracked = new OriginalTmpFontRecord { Text = text, Font = current, OriginalMaterial = currentMaterial };
                    _originalTmpFonts[id] = tracked;
                }

                tracked!.Applied = target;
                if (mixed)
                {
                    ApplyMixedMaterial(text, target, tracked);
                }

                text.havePropertiesChanged = true;
                return true;
            }

            if (target != null && invalidateLayout)
            {
                text.havePropertiesChanged = true;
            }

            return false;
        }

        private bool ProcessUiText(Text text)
        {
            if (!IsLoadedSceneText(text))
            {
                return false;
            }

            var target = _replacementUnityFont;
            if (!ShouldMonitorTexts() || target == null)
            {
                return RestoreOriginalFontIfTracked(text);
            }

            if (!text.isActiveAndEnabled)
            {
                return false;
            }

            if (IsExcludedFontScope(text.transform))
            {
                return RestoreOriginalFontIfTracked(text);
            }

            var current = text.font;
            if (current == null)
            {
                return false;
            }

            if (current != target)
            {
                text.font = target;
                TrackOverride(text, current, target);
                return true;
            }

            return false;
        }

    }
}
