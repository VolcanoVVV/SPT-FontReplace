using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;

namespace FontReplace
{
    // Drive the production coroutine with a deterministic frame pump.
    // Unity resource loading, native setters and BepInEx persistence are test doubles.
    public partial class FontReplacePlugin
    {
        public static void Main()
        {
            new FontReplacePlugin().CheckSubtitleScopes();
            var plugin = new FontReplacePlugin();
            UnityEngine.Object.Texts = Enumerable.Range(0, 190).Select(_ => new TMP_Text()).ToArray();
            plugin.Select("good");
            Check(plugin._applied == null && plugin.Saved == "old", "OnGUI must only enqueue");
            plugin.Step();
            Check(plugin.Saved == "old", "The candidate must remain unsaved during loading");
            plugin.Step();
            Check(plugin.Saved == "old" && plugin._writes > 0 && plugin._writes <= MaxTextsPerFrame,
                "The first batch must finish without committing the selection");
            plugin.Finish();
            Check(plugin.Saved == "good" && plugin._writes == 190, "Commit after the last batch");
            Check(plugin._observedSaveGuard, "Prevent a recursive apply when writing config");

            var lastGoodFont = plugin._cache["good"];
            plugin.Select("good", reload: true);
            plugin.Finish();
            Check(ReferenceEquals(plugin._cache["good"], lastGoodFont) &&
                ReferenceEquals(plugin._activeFont, lastGoodFont), "Failed reload of the same file must restore the last working instance");

            plugin.Select("invalid");
            plugin.Finish();
            Check(plugin.Saved == "good" && plugin._applied == "good", "Load failure must preserve the last good font");

            plugin.Select("obsolete");
            plugin.Step();
            plugin.Select("new");
            plugin.Finish();
            Check(plugin.Saved == "new" && !plugin._savedChoices.Contains("obsolete"),
                "Superseded load must never be committed");

            plugin.Select("broken-during-refresh");
            plugin.Finish();
            Check(plugin.Saved == "new" && plugin._applied == "new", "Failed refresh must roll back to the saved choice");

            plugin.Select("obsolete-during-refresh");
            plugin.Step();
            plugin.Step();
            var inactiveText = new TMP_Text { isActiveAndEnabled = false };
            plugin._originalTmpFonts.Add(1, new OriginalTmpFontRecord { Text = inactiveText });
            plugin.Select(string.Empty);
            plugin.Finish();
            Check(plugin.Saved == string.Empty && plugin._applied == null &&
                !plugin._savedChoices.Contains("obsolete-during-refresh"), "Restore can supersede a partially applied font");
            Check(ReferenceEquals(plugin._lastRefreshed, inactiveText), "Restore must include tracked inactive controls");

            plugin.Select("latin", western: true);
            plugin.Finish();
            Check(plugin.WesternSaved == "latin" && plugin._appliedWestern == "latin" && plugin.Saved == string.Empty,
                "A Western font can be applied independently");
            plugin.Select("invalid", western: true);
            plugin.Finish();
            Check(plugin.WesternSaved == "latin" && plugin._appliedWestern == "latin",
                "Invalid Western selection must leave the current font and config intact");
            plugin.Select("broken-during-refresh", western: true);
            plugin.Finish();
            Check(plugin.WesternSaved == "latin" && plugin._appliedWestern == "latin",
                "Failing Western refresh must roll back to the saved selection");

            plugin.Select("chinese");
            plugin.Finish();
            plugin.Select("obsolete-western", western: true);
            plugin.Step();
            plugin._currentLocaleRaw = "es-mx";
            plugin.QueueFontRefresh("localeUpdated", cancelCurrent: true);
            plugin.Finish();
            Check(plugin._applied == "latin-american" && plugin._activeWesternFont == null,
                "A Latin-script locale applies its main font and ignores legacy Western selections");
            var latinProfile = plugin._fontProfiles["es-mx"];
            plugin.QueueFontSelection(latinProfile, "unavailable-western", reload: false, western: true);
            plugin.Finish();
            Check(latinProfile.WesternBundle.Value == "latin-mx" && plugin._activeWesternFont == null,
                "An unavailable Western picker must preserve saved data and leave the font unapplied");
            Check(plugin.WesternSaved == "latin" && !plugin._savedChoices.Contains("obsolete-western"),
                "A superseded Western selection must not affect either locale");
            plugin._currentLocaleRaw = "ch";
            plugin.QueueFontRefresh("localeUpdated", cancelCurrent: true);
            plugin.Finish();
            Check(plugin._applied == "chinese" && plugin._appliedWestern == "latin",
                "Changing back to the first locale must restore its saved font pair");
            Check(new[] { "ch", "jp", "kr", "ru", "th" }.All(SupportsSeparateWesternFont),
                "Non-Latin game locales offer a separate Western font");
            Check(new[] { "en", "es-mx", "fr", "ge", "vi" }.All(locale => !SupportsSeparateWesternFont(locale)),
                "Latin-script game locales use one custom font picker");
            Console.WriteLine("Font work regression tests passed.");
        }

        private readonly Entry<bool> _modEnabled = new(true);
        private string _currentLocaleRaw = "ch";
        private readonly bool _shuttingDown = false;
        private readonly Dictionary<string, LanguageFontProfile> _fontProfiles = new();
        private readonly Dictionary<int, OriginalTmpFontRecord> _originalTmpFonts = new();
        private readonly Dictionary<int, OriginalUiFontRecord> _originalUnityFonts = new();
        private readonly Dictionary<string, LoadedFont> _cache = new();
        private LoadedFont? _activeFont;
        private LoadedFont? _activeWesternFont;
        private TMP_Text? _lastRefreshed;
        private readonly UnityEngine.UI.Text? _replacementUnityFont = null;
        private readonly List<string> _savedChoices = new();
        private TMP_Text? _replacementFontAsset;
        private bool _isLocaleFontActive;
        private string _activeLocaleKey = string.Empty;
        private string? _applied;
        private string? _appliedWestern;
        private int _writes;
        private bool _observedSaveGuard;
        private IEnumerator? _job;
        private FakeLogger Logger { get; } = new();
        private string Saved => _fontProfiles["ch"].Bundle.Value;
        private string WesternSaved => _fontProfiles["ch"].WesternBundle.Value;

        private FontReplacePlugin()
        {
            var profile = new LanguageFontProfile("ch");
            profile.Bundle.Changed = value =>
            {
                _savedChoices.Add(value);
                _observedSaveGuard |= _savingFontSelection;
            };
            profile.WesternBundle.Changed = value =>
            {
                _savedChoices.Add(value);
                _observedSaveGuard |= _savingFontSelection;
            };
            _fontProfiles.Add("ch", profile);
            _fontProfiles.Add("es-mx", new LanguageFontProfile("es-mx"));
            _fontProfiles["es-mx"].Bundle.Value = "latin-american";
            _fontProfiles["es-mx"].WesternBundle.Value = "latin-mx";
        }

        private static void Check(bool condition, string failure)
        {
            if (!condition)
            {
                throw new InvalidOperationException(failure);
            }
        }

        private void Select(string value, bool reload = false, bool western = false) => QueueFontSelection(_fontProfiles["ch"], value, reload, western);
        private void StartCoroutine(IEnumerator job) { _job = job; Step(); }
        private void Step() { if (_job?.MoveNext() == false) _job = null; }
        private void Finish()
        {
            for (int frame = 0; frame < 1000 && _job != null; frame++) Step();
            Check(_job == null, "Font worker failed to reach idle");
        }

        private IEnumerator LoadFontAsset(FontWork work, string picked, bool reload, Action<LoadedFont?> onLoaded)
        {
            yield return null;
            if (picked == "invalid") yield break;
            onLoaded(reload || !_cache.TryGetValue(picked, out var cached)
                ? new LoadedFont { FailRefresh = picked == "broken-during-refresh" || reload }
                : cached);
        }

        private static IEnumerator PrepareWesternFont(LoadedFont font) { yield break; }
        private static bool HasWesternFont(LoadedFont font) => true;
        private void CommitFontCache(string name, LoadedFont font) => _cache[name] = font;

        private bool SetActiveFont(object? manager, string locale, string picked, LoadedFont? font,
            string westernName, LoadedFont? westernFont, bool originalEnglish)
        {
            _activeLocaleKey = locale;
            _applied = picked;
            _activeFont = font;
            _appliedWestern = westernName;
            _activeWesternFont = westernFont;
            _replacementFontAsset = new TMP_Text();
            _isLocaleFontActive = true;
            return true;
        }

        private void ClearActiveFont()
        {
            _isLocaleFontActive = false;
            _applied = null;
            _activeFont = null;
            _appliedWestern = null;
            _activeWesternFont = null;
        }
        private bool ProcessTmpText(TMP_Text text, bool invalidateLayout = false)
        {
            if (_activeFont?.FailRefresh == true || _activeWesternFont?.FailRefresh == true)
                throw new InvalidOperationException("Simulated setter failure");
            _lastRefreshed = text;
            _writes++;
            return true;
        }

        private static bool ProcessUiText(UnityEngine.UI.Text text) => false;
        private static void PruneOriginalFontCaches() { }
        private static void ApplyConfigUiLocalization(string locale) { }
        private static string NormalizeLocaleKey(string locale) => locale;
        private static string UiText(string key) => key;
        private static void ShowFontUiHint(string text, float seconds = 2) { }

        private sealed class LanguageFontProfile(string localeKey)
        {
            public readonly string LocaleKey = localeKey;
            public readonly Entry<string> Bundle = new("old");
            public readonly Entry<string> WesternBundle = new(string.Empty);
            public readonly Entry<bool> UseOriginalEnglish = new(false);
        }
        private sealed class LoadedFont { public bool FailRefresh; }
        private sealed class OriginalTmpFontRecord { public TMP_Text Text = new(); public TMP_Text Applied { get; set; } = new(); }
        private sealed class OriginalUiFontRecord { public UnityEngine.UI.Text Text = new(); }
        private sealed class FakeLogger { public void LogInfo(string text) { } public void LogError(string text) { } public void LogWarning(string text) { } }
        private static class LocaleManagerCompat { public static object? GetInstance(FakeLogger logger) => null; }
        private sealed class Entry<T>(T initial)
        {
            private T _value = initial;
            public Action<T>? Changed;
            public T Value { get => _value; set { _value = value; Changed?.Invoke(value); } }
        }
    }
}

namespace UnityEngine
{
    public enum FindObjectsInactive { Exclude }
    public enum FindObjectsSortMode { None }
    public sealed class Object
    {
        public static TMP_Text[] Texts = Array.Empty<TMP_Text>();
        public static T[] FindObjectsByType<T>(FindObjectsInactive inactive, FindObjectsSortMode sort)
            => typeof(T) == typeof(TMP_Text) ? (T[])(object)Texts : Array.Empty<T>();
    }
    public class Behaviour { public bool isActiveAndEnabled { get; set; } = true; public GameObject gameObject => new(); }
    public sealed class GameObject { public Scene scene => new(); }
    public sealed class Scene { public bool isLoaded => true; public bool IsValid() => true; }
}

namespace TMPro { public sealed class TMP_Text : UnityEngine.Behaviour { public TMP_Text? font; public bool havePropertiesChanged; } }
namespace UnityEngine.UI { public sealed class Text : Behaviour { } }
