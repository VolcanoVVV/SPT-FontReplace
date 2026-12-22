#if !IL2CPP
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private const int MonoRawFontSize = 90;
        private static readonly ConditionalWeakTable<Font, MonoRawFontSource> MonoRawFontSources =
            new ConditionalWeakTable<Font, MonoRawFontSource>();
        private static readonly MethodInfo MonoLoadUnityFontFace = AccessTools.Method(
            typeof(FontEngine), nameof(FontEngine.LoadFontFace), new[] { typeof(Font), typeof(int) });
        private static readonly MethodInfo MonoGetDefaultSdfShader = AccessTools.PropertyGetter(
            typeof(ShaderUtilities), "ShaderRef_MobileSDF");
        private static readonly Func<Shader> MonoDefaultSdfShader =
            AccessTools.MethodDelegate<Func<Shader>>(MonoGetDefaultSdfShader);
        private Harmony? _monoRawFontHarmony;

        private sealed class MonoRawFontSource
        {
            internal readonly string Path;
            internal readonly Shader Shader;
            internal readonly byte[]? FontBytes;

            internal MonoRawFontSource(string path, Shader shader, byte[]? fontBytes)
            {
                Path = path;
                Shader = shader;
                FontBytes = fontBytes;
            }
        }

        private TMP_FontAsset? CreateMonoRawFontAsset(string path, string picked, out Font? sourceFont)
        {
            sourceFont = null;
            var shader = MonoDefaultSdfShader();
            if (shader == null || !shader.isSupported)
            {
                shader = Shader.Find("TextMeshPro/Distance Field");
            }
            if (shader == null || !shader.isSupported)
            {
                shader = TMP_Settings.defaultFontAsset?.material?.shader;
            }
            if (shader == null || !shader.isSupported ||
                shader.name.IndexOf("Distance Field", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Logger.LogWarning("[FontReplace] 游戏未提供可用的 TextMesh Pro SDF 着色器: " + picked);
                return null;
            }

            FontEngine.InitializeFontEngine();
            byte[]? fontBytes = null;
            var pathResult = FontEngine.LoadFontFace(path, MonoRawFontSize);
            if (pathResult != FontEngineError.Success)
            {
                // A byte-backed face also supports files whose paths the native loader cannot open.
                fontBytes = File.ReadAllBytes(path);
                var bytesResult = FontEngine.LoadFontFace(fontBytes, MonoRawFontSize);
                if (bytesResult != FontEngineError.Success)
                {
                    Logger.LogWarning("[FontReplace] FontEngine 无法读取字体: " + picked +
                        " (path=" + pathResult + ", bytes=" + bytesResult + ")");
                    return null;
                }
            }

            PatchMonoRawFontLoading();

            // Legacy TMP requires a Font reference. Only this placeholder resolves to the raw file.
            sourceFont = new Font { name = Path.GetFileNameWithoutExtension(picked) };
            MonoRawFontSources.Add(sourceFont, new MonoRawFontSource(path, shader, fontBytes));
            var fontAsset = TMP_FontAsset.CreateFontAsset(sourceFont, MonoRawFontSize, 9, GlyphRenderMode.SDFAA, 1024, 1024);
            if (fontAsset == null)
            {
                Logger.LogWarning("[FontReplace] 旧版 TMP 未能从已读取的字体创建资产: " + picked);
                return null;
            }

            Logger.LogInfo("[FontReplace] Mono 原始字体已通过 FontEngine 读取: " + picked +
                ", shader=" + shader.name + ", source=" + (fontBytes == null ? "path" : "bytes"));
            return fontAsset;
        }

        private void PatchMonoRawFontLoading()
        {
            if (_monoRawFontHarmony != null)
            {
                return;
            }

            var tmpType = typeof(TMP_FontAsset);
            var factory = AccessTools.Method(tmpType, nameof(TMP_FontAsset.CreateFontAsset), new[]
            {
                typeof(Font), typeof(int), typeof(int), typeof(GlyphRenderMode), typeof(int), typeof(int),
                typeof(AtlasPopulationMode), typeof(bool)
            });
            var targets = new[]
            {
                factory,
                AccessTools.Method(tmpType, "AddSynthesizedCharactersAndFaceMetrics"),
                AccessTools.Method(tmpType, "GetGlyphIndex", new[] { typeof(uint) }),
                AccessTools.Method(tmpType, nameof(TMP_FontAsset.TryAddCharacters),
                    new[] { typeof(uint[]), typeof(uint[]).MakeByRefType(), typeof(bool) }),
                AccessTools.Method(tmpType, nameof(TMP_FontAsset.TryAddCharacters),
                    new[] { typeof(string), typeof(string).MakeByRefType(), typeof(bool) }),
                AccessTools.Method(tmpType, "TryAddCharacterInternal"),
                AccessTools.Method(tmpType, "TryGetCharacter_and_QueueRenderToTexture")
            };
            if (targets.Any(method => method == null || !PatchProcessor.ReadMethodBody(method)
                .Any(instruction => Equals(instruction.Value, MonoLoadUnityFontFace))) ||
                !PatchProcessor.ReadMethodBody(factory).Any(instruction => Equals(instruction.Value, MonoGetDefaultSdfShader)))
            {
                throw new InvalidOperationException("当前 Mono TMP 缺少可适配的字体创建入口。");
            }

            var harmony = new Harmony(PluginGuid + ".mono-raw-font");
            // Subtitle wraps the preceding loader and delegates fonts it doesn't own.
            var transpiler = new HarmonyMethod(typeof(FontReplacePlugin), nameof(UseMonoRawFontSource))
            {
                before = new[] { "com.volcano.subtitle.mono-raw-font" }
            };
            try
            {
                foreach (var target in targets)
                {
                    harmony.Patch(target, transpiler: transpiler);
                }

                _monoRawFontHarmony = harmony;
            }
            catch
            {
                harmony.UnpatchSelf();
                throw;
            }
        }

        private static IEnumerable<CodeInstruction> UseMonoRawFontSource(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var loadSource = AccessTools.Method(typeof(FontReplacePlugin), nameof(LoadMonoRawFontFace));
            var getShader = AccessTools.Method(typeof(FontReplacePlugin), nameof(GetMonoRawFontShader));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(MonoLoadUnityFontFace))
                {
                    instruction.operand = loadSource;
                }
                else if (original.IsStatic && original.Name == nameof(TMP_FontAsset.CreateFontAsset) &&
                    instruction.Calls(MonoGetDefaultSdfShader))
                {
                    var loadFont = new CodeInstruction(OpCodes.Ldarg_0);
                    instruction.MoveLabelsTo(loadFont);
                    instruction.MoveBlocksTo(loadFont);
                    yield return loadFont;
                    instruction.operand = getShader;
                }

                yield return instruction;
            }
        }

        private static FontEngineError LoadMonoRawFontFace(Font font, int pointSize)
        {
            if (ReferenceEquals(font, null) || !MonoRawFontSources.TryGetValue(font, out var source))
            {
                return FontEngine.LoadFontFace(font, pointSize);
            }

            return source.FontBytes != null
                ? FontEngine.LoadFontFace(source.FontBytes, pointSize)
                : FontEngine.LoadFontFace(source.Path, pointSize);
        }

        private static Shader GetMonoRawFontShader(Font font)
        {
            return !ReferenceEquals(font, null) && MonoRawFontSources.TryGetValue(font, out var source)
                ? source.Shader
                : MonoDefaultSdfShader();
        }
    }
}
#endif
