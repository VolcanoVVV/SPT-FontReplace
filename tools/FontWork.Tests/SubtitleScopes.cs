using System;
using System.Collections.Generic;
using UnityEngine;

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private readonly Entry<bool> _excludeVolcanoSubtitle = new(true);
        private readonly Entry<bool> _excludeConfiguredModGui = new(false);
        private readonly Entry<string> _excludedGuiRootNames = new("");
        private readonly Entry<string> _excludedAssemblyKeywords = new("");
        private readonly HashSet<string> _customExcludedRootNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _customExcludedAssemblyKeywords = new();
        private readonly Dictionary<Type, bool> _excludedComponentTypeCache = new();

        private void CheckSubtitleScopes()
        {
            var hud = new Transform("BattleUIScreen");
            var label = new Transform("Caption");
            var parent = new Transform("Panel", hud);
            label.parent = parent;
            foreach (var root in new[]
            {
                "VolcanoNativeCaption", "VolcanoSubtitleCanvas", "VolcanoWorld3DOverlay",
                "Subtitle.DebugDiagnostics", "Subtitle.DebugUI", "SubtitleRoot", "SubtitleStackPanel",
                "DanmakuLayer", "World3DBubble", "SubtitleSettingsWindow", "SettingsWindowCanvas",
                "SubtitlePreviewPane", "PhraseFilterPanel", "PhraseFilterCanvas"
            })
            {
                parent.parent = new Transform(root, hud);
                Check(IsExcludedFontScope(label), $"Missing Subtitle scope: {root}");
                Check(!IsExcludedFontScope(hud), "Do not exclude the game HUD hosting a caption");
                _excludeVolcanoSubtitle.Value = false;
                Check(!IsExcludedFontScope(label), $"Exclusion toggle ignored for {root}");
                _excludeVolcanoSubtitle.Value = true;
            }

            parent.parent = new Transform("VolcanoNativeCaptionOther", hud);
            Check(!IsExcludedFontScope(label), "Reused labels and similar names must remain eligible");
            _excludeVolcanoSubtitle.Value = false;
            _excludeConfiguredModGui.Value = true;
            _excludedGuiRootNames.Value = "OtherRoot; BattleUIScreen";
            RebuildExclusionRules();
            Check(IsExcludedFontScope(label), "Custom rules must work independently of Subtitle");
            Console.WriteLine("Subtitle scope regression tests passed.");
        }
    }
}

namespace UnityEngine
{
    public class MonoBehaviour : Behaviour { }
    public sealed class Transform(string name, Transform? parent = null)
    {
        public string name { get; } = name;
        public Transform? parent { get; set; } = parent;
        public T[] GetComponents<T>() => Array.Empty<T>();
    }
}
