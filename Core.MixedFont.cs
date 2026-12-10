using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
#if IL2CPP
using FontAssetList = Il2CppSystem.Collections.Generic.List<TMPro.TMP_FontAsset>;
#else
using FontAssetList = System.Collections.Generic.List<TMPro.TMP_FontAsset>;
#endif

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private TMP_FontAsset? _originalEnglishSource;
        private TMP_FontAsset? _originalEnglishGlyphs;
        private TMP_FontAsset? _mixedFont;
        private TMP_FontAsset? _mixedOriginal;
        private TMP_FontAsset? _mixedWestern;
        private TMP_FontAsset? _mixedLanguage;
        private readonly Dictionary<(float Normal, float Bold, int FallbackId), TMP_FontAsset> _mixedSpacingFonts =
            new Dictionary<(float, float, int), TMP_FontAsset>();
        private bool _warnedMissingEnglishSource;
        private static readonly string WesternCharacters = BuildWesternCharacters();

        private TMP_FontAsset? GetMixedFont(TMP_FontAsset? english, bool useOriginalEnglish, TMP_FontAsset? western, TMP_FontAsset? language)
        {
            var original = useOriginalEnglish ? GetOriginalEnglishGlyphs(english) : null;
            var first = original ?? western;
            if (first == null)
            {
                ClearMixedFont();
                return language;
            }

            if (_mixedFont != null && _mixedOriginal == original && _mixedWestern == western && _mixedLanguage == language)
            {
                return _mixedFont;
            }

            var mixed = Object.Instantiate(first);
            mixed.name = first.name + " (FontReplace Mixed)";
            var fallbacks = new FontAssetList();
            if (original != null && western != null)
            {
                fallbacks.Add(western);
            }
            if (language != null)
            {
                fallbacks.Add(language);
            }

            mixed.fallbackFontAssetTable = fallbacks;
            mixed.ReadFontAssetDefinition();
            _mixedFont = mixed;
            _mixedOriginal = original;
            _mixedWestern = western;
            _mixedLanguage = language;
            _mixedSpacingFonts.Clear();
            return mixed;
        }

        private void ClearMixedFont()
        {
            _mixedFont = null;
            _mixedOriginal = null;
            _mixedWestern = null;
            _mixedLanguage = null;
            _mixedSpacingFonts.Clear();
        }

        private TMP_FontAsset? GetOriginalEnglishGlyphs(TMP_FontAsset? english)
        {
            if (!HasEnglishGlyphs(english))
            {
                english = TMP_Settings.defaultFontAsset;
            }

            if (!HasEnglishGlyphs(english))
            {
                if (!_warnedMissingEnglishSource)
                {
                    Logger.LogWarning("[FontReplace] 未找到可用的游戏原版英文字体。");
                    _warnedMissingEnglishSource = true;
                }
                return null;
            }

            _warnedMissingEnglishSource = false;
            if (_originalEnglishGlyphs == null || _originalEnglishSource != english)
            {
                _originalEnglishGlyphs = CloneWesternGlyphs(english!);
                _originalEnglishSource = english;
                Logger.LogInfo("[FontReplace] 混排优先使用原版英文字体: " + english!.name);
            }
            return _originalEnglishGlyphs;
        }

        private static IEnumerator PrepareWesternFont(LoadedFont loaded)
        {
            if (loaded.WesternGlyphs != null || !HasRenderableFontResources(loaded.TmpFont))
            {
                yield break;
            }

            var source = loaded.TmpFont;
            if (source.atlasPopulationMode != AtlasPopulationMode.Static)
            {
                // A static clone can safely filter by script. Populate its source atlas in batches first.
                const int batchSize = 32;
                for (int start = 0; start < WesternCharacters.Length; start += batchSize)
                {
                    source.TryAddCharacters(WesternCharacters.Substring(start, System.Math.Min(batchSize, WesternCharacters.Length - start)), out _);
                    yield return null;
                }
            }

            var glyphs = CloneWesternGlyphs(source);
            if (glyphs.characterTable.Count != 0)
            {
                var faceInfo = glyphs.faceInfo;
                faceInfo.scale = loaded.BaseScale;
                glyphs.faceInfo = faceInfo;
                loaded.WesternGlyphs = glyphs;
            }
            else
            {
                Object.Destroy(glyphs);
            }
        }

        private static bool HasWesternFont(LoadedFont loaded) => loaded.WesternGlyphs != null;

        private static TMP_FontAsset CloneWesternGlyphs(TMP_FontAsset source)
        {
            var font = Object.Instantiate(source);
            font.name = source.name + " (FontReplace Western)";
            font.atlasPopulationMode = AtlasPopulationMode.Static;
            var characters = font.characterTable;
            for (int i = characters.Count - 1; i >= 0; i--)
            {
                if (!IsWesternCharacter(characters[i].unicode))
                {
                    characters.RemoveAt(i);
                }
            }

            var weights = font.fontWeightTable;
            for (int i = 0; weights != null && i < weights.Length; i++)
            {
                weights[i] = new TMP_FontWeightPair();
            }
            font.fallbackFontAssetTable = new FontAssetList();
            font.ReadFontAssetDefinition();
            return font;
        }

        private TMP_FontAsset GetMixedFontWithSpacing(TMP_FontAsset mixed, TMP_FontAsset original)
        {
            // Keep the control's game font for non-Western glyphs when the language picker is empty.
            bool useControlFallback = _mixedLanguage == null;
            float normal = original.normalSpacingOffset;
            float bold = original.boldSpacing;
            if (float.IsNaN(normal) || float.IsInfinity(normal) || float.IsNaN(bold) || float.IsInfinity(bold))
            {
                normal = mixed.normalSpacingOffset;
                bold = mixed.boldSpacing;
            }
            if (!useControlFallback && mixed.normalSpacingOffset == normal && mixed.boldSpacing == bold)
            {
                return mixed;
            }

            var key = (normal, bold, useControlFallback ? original.GetInstanceID() : 0);
            if (!_mixedSpacingFonts.TryGetValue(key, out var font) || font == null)
            {
                font = Object.Instantiate(mixed);
                font.name = mixed.name + " - " + font.GetInstanceID();
                font.normalSpacingOffset = normal;
                font.boldSpacing = bold;
                var fallbacks = new FontAssetList();
                var sourceFallbacks = mixed.fallbackFontAssetTable;
                for (int i = 0; i < sourceFallbacks.Count; i++)
                {
                    fallbacks.Add(sourceFallbacks[i]);
                }
                if (useControlFallback)
                {
                    fallbacks.Add(original);
                }
                font.fallbackFontAssetTable = fallbacks;
                font.ReadFontAssetDefinition();
                _mixedSpacingFonts[key] = font;
            }

            return font;
        }

        private static void ApplyMixedMaterial(TMP_Text text, TMP_FontAsset target, OriginalTmpFontRecord record)
        {
            var original = record.OriginalMaterial;
            var standard = target.material;
            if (original == null || standard == null || standard.mainTexture == null || original == standard)
            {
                return;
            }

            if (original.mainTexture == standard.mainTexture)
            {
                text.fontSharedMaterial = original;
                return;
            }

            if (!original.HasProperty(ShaderUtilities.ID_GradientScale) ||
                !standard.HasProperty(ShaderUtilities.ID_GradientScale))
            {
                return;
            }

            var material = TMP_MaterialManager.GetFallbackMaterial(original, standard);
            if (material != null)
            {
                TMP_MaterialManager.AddFallbackMaterialReference(material);
                record.MixedMaterialReference = material;
                text.fontSharedMaterial = material;
            }
        }

        private static void ReleaseMixedMaterial(OriginalTmpFontRecord record, TMP_Text? text = null)
        {
            var material = record.MixedMaterialReference;
            record.MixedMaterialReference = null;
            if (material != null)
            {
                if (text != null && text.fontSharedMaterial == material && text.font != null)
                {
                    text.fontSharedMaterial = text.font.material;
                }

                TMP_MaterialManager.ReleaseFallbackMaterial(material);
            }
        }

        private static bool HasEnglishGlyphs(TMP_FontAsset? font)
        {
            return font != null && HasRenderableFontResources(font) &&
                font.HasCharacter('A') && font.HasCharacter('a') && font.HasCharacter('0');
        }

        private static bool IsWesternCharacter(uint unicode)
        {
            return (unicode >= 0x20 && unicode <= 0x7E) ||    // ASCII including digits and punctuation
                (unicode >= 0xA0 && unicode <= 0x024F) ||   // Latin supplement and extended Latin
                (unicode >= 0x1E00 && unicode <= 0x1EFF);  // Latin Extended Additional
        }

        private static string BuildWesternCharacters()
        {
            var characters = new StringBuilder();
            for (uint unicode = 0x20; unicode <= 0x1EFF; unicode++)
            {
                if (IsWesternCharacter(unicode))
                {
                    characters.Append((char)unicode);
                }
            }
            return characters.ToString();
        }
    }
}
