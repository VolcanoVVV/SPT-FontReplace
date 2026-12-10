using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private void OnModEnabledSettingChanged(object? sender, EventArgs e)
        {
            if (_modEnabled.Value)
            {
                Logger.LogInfo("[FontReplace] 模组已启用。");
                SetupTextMonitoring();
                QueueFontRefresh("modEnabled", cancelCurrent: true);
            }
            else
            {
                Logger.LogInfo("[FontReplace] 模组已禁用，开始恢复原版字体。");
                QueueFontRefresh("modDisabled", cancelCurrent: true);
            }
        }

        private void RestoreOriginalFonts()
        {
            foreach (var record in new List<OriginalTmpFontRecord>(_originalTmpFonts.Values))
            {
                if (IsLoadedSceneText(record.Text))
                {
                    RestoreOriginalFontIfTracked(record.Text);
                }
                else
                {
                    ReleaseMixedMaterial(record);
                }
            }

            foreach (var record in new List<OriginalUiFontRecord>(_originalUnityFonts.Values))
            {
                if (IsLoadedSceneText(record.Text))
                {
                    RestoreOriginalFontIfTracked(record.Text);
                }
            }

            _originalTmpFonts.Clear();
            _originalUnityFonts.Clear();
        }

        private bool RestoreOriginalFontIfTracked(TMP_Text text)
        {
            int id = text.GetInstanceID();
            if (!_originalTmpFonts.TryGetValue(id, out var record) || record.Text != text)
            {
                return false;
            }

            var current = text.font;
            bool restore = record.Font != null && current != null && current == record.Applied;
            if (restore)
            {
                text.font = record.Font;
                if (record.OriginalMaterial != null)
                {
                    text.fontSharedMaterial = record.OriginalMaterial;
                }
                text.havePropertiesChanged = true;
            }
            ReleaseMixedMaterial(record, text);
            _originalTmpFonts.Remove(id);
            return restore;
        }

        private bool RestoreOriginalFontIfTracked(Text text)
        {
            int id = text.GetInstanceID();
            if (!_originalUnityFonts.TryGetValue(id, out var record) || record.Text != text)
            {
                return false;
            }

            var current = text.font;
            bool restore = record.Font != null && current != null && current == record.Applied;
            if (restore)
            {
                text.font = record.Font;
            }

            _originalUnityFonts.Remove(id);
            return restore;
        }

        private void TrackOverride(Text text, Font current, Font target)
        {
            int id = text.GetInstanceID();
            if (_originalUnityFonts.TryGetValue(id, out var existing) && existing.Text == text && existing.Applied == current)
            {
                existing.Applied = target;
                return;
            }

            _originalUnityFonts[id] = new OriginalUiFontRecord { Text = text, Font = current, Applied = target };
        }

        private void PruneOriginalFontCaches()
        {
            var deadTmpIds = new List<int>();
            foreach (var pair in _originalTmpFonts)
            {
                if (pair.Value.Text == null)
                {
                    ReleaseMixedMaterial(pair.Value);
                    deadTmpIds.Add(pair.Key);
                }
            }
            for (int i = 0; i < deadTmpIds.Count; i++)
            {
                _originalTmpFonts.Remove(deadTmpIds[i]);
            }

            var deadUiIds = new List<int>();
            foreach (var pair in _originalUnityFonts)
            {
                if (pair.Value.Text == null)
                {
                    deadUiIds.Add(pair.Key);
                }
            }
            for (int i = 0; i < deadUiIds.Count; i++)
            {
                _originalUnityFonts.Remove(deadUiIds[i]);
            }
        }
    }
}
