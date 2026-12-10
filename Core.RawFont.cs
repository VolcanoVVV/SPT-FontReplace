using System;
using System.Buffers.Binary;
using System.IO;
using TMPro;
using UnityEngine;
#if IL2CPP
using UnityEngine.TextCore.LowLevel;
#endif

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private static bool IsRawFontFile(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".ttf", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".otf", StringComparison.OrdinalIgnoreCase);
        }

        private LoadedFont? ReadRawFontAsset(string path, string picked, FileInfo stamp)
        {
            if (!HasSfntTableDirectory(path))
            {
                Logger.LogWarning("[FontReplace] 文件不是有效的单字体 TTF/OTF，或字体表已损坏: " + picked);
                return null;
            }

            TMP_FontAsset? asset = null;
#if !IL2CPP
            Font? monoFontSource = null;
#endif
            bool registered = false;
            try
            {
#if IL2CPP
                // The path overload creates a Dynamic asset backed by the file. DynamicOS can look up the family in Windows instead.
                asset = TMP_FontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA,
                    1024, 1024);
#else
                asset = CreateMonoRawFontAsset(path, picked, out monoFontSource);
                if (asset == null)
                {
                    return null;
                }
#endif
                if (asset == null || !HasRenderableFontResources(asset))
                {
                    Logger.LogWarning("[FontReplace] 无法为 TTF/OTF 创建 TMP 字体、图集或材质: " + picked);
                    return null;
                }

                // Exercise the path-backed atlas before applying. Missing sample glyphs are valid for subset fonts.
                const string sample = "Aa012中日한А";
                asset.TryAddCharacters(sample, out var missing);
                asset.name = Path.GetFileNameWithoutExtension(picked);
                var loaded = RegisterLoadedFont(picked, stamp, asset, null, "TTF/OTF");
                registered = true;
                Logger.LogInfo("[FontReplace] 原始字体试绘字符数=" + (sample.Length - (missing?.Length ?? 0)) + "/" + sample.Length + ": " + picked);
                return loaded;
            }
            finally
            {
                if (!registered && asset != null)
                {
                    // This font has never been installed on text. Its runtime atlas and material are private.
                    var atlases = asset.atlasTextures;
                    for (int i = 0; atlases != null && i < atlases.Length; i++)
                    {
                        UnityEngine.Object.Destroy(atlases[i]);
                    }

                    UnityEngine.Object.Destroy(asset.material);
                    UnityEngine.Object.Destroy(asset);
                }

#if !IL2CPP
                if (!registered && monoFontSource != null)
                {
                    MonoRawFontSources.Remove(monoFontSource);
                    UnityEngine.Object.Destroy(monoFontSource);
                }
#endif
            }
        }

        private static bool HasSfntTableDirectory(string path)
        {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            if (file.Length < header.Length)
            {
                return false;
            }

            if (!TryReadFontTable(file, header))
            {
                return false;
            }

            uint signature = BinaryPrimitives.ReadUInt32BigEndian(header);
            int tableCount = BinaryPrimitives.ReadUInt16BigEndian(header[4..]);
            int directoryEnd = header.Length + tableCount * 16;
            if ((signature != 0x00010000 && signature != 0x4F54544F && signature != 0x74727565) ||
                tableCount == 0 || directoryEnd > file.Length)
            {
                return false;
            }

            Span<byte> table = stackalloc byte[16];
            for (int i = 0; i < tableCount; i++)
            {
                if (!TryReadFontTable(file, table))
                {
                    return false;
                }

                uint offset = BinaryPrimitives.ReadUInt32BigEndian(table[8..]);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(table[12..]);
                if ((length != 0 && offset < directoryEnd) || (long)offset + length > file.Length)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryReadFontTable(Stream stream, Span<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                int bytesRead = stream.Read(buffer);
                if (bytesRead == 0)
                {
                    return false;
                }

                buffer = buffer[bytesRead..];
            }

            return true;
        }
    }
}
