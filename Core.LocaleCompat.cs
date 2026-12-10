using BepInEx.Logging;
using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
#if GAME_4_1 || GAME_5_0
using LocalizationManager = EFT.LocalizationManager;
#else
using LocalizationManager = LocaleManagerClass;
#endif

namespace FontReplace
{
    public partial class FontReplacePlugin
    {
        private static class LocaleManagerCompat
        {
            private static readonly BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private static readonly BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            private static PropertyInfo? s_singletonProperty;
            private static FieldInfo? s_singletonField;
            private static MemberInfo? s_currentLanguageMember;
#if !IL2CPP
            private static MemberInfo? s_fontMapMember;
#endif

            public static LocalizationManager? GetInstance(ManualLogSource logger)
            {
                try
                {
                    var type = typeof(LocalizationManager);
                    if (s_singletonProperty == null)
                    {
                        foreach (var name in new[] { "Instance", "LocalizationManager", "LocaleManagerClass" })
                        {
                            var property = type.GetProperty(name, AnyStatic);
                            if (property != null && property.PropertyType == type && property.GetIndexParameters().Length == 0)
                            {
                                s_singletonProperty = property;
                                break;
                            }
                        }

                        if (s_singletonProperty == null)
                        {
                            foreach (var property in type.GetProperties(AnyStatic))
                            {
                                if (property.PropertyType == type && property.GetIndexParameters().Length == 0)
                                {
                                    s_singletonProperty = property;
                                    break;
                                }
                            }
                        }
                    }

                    if (s_singletonProperty?.GetValue(null, null) is LocalizationManager propertyValue)
                    {
                        return propertyValue;
                    }

                    if (s_singletonField == null)
                    {
                        foreach (var field in type.GetFields(AnyStatic))
                        {
                            if (field.FieldType == type)
                            {
                                s_singletonField = field;
                                break;
                            }
                        }
                    }

                    return s_singletonField?.GetValue(null) as LocalizationManager;
                }
                catch (Exception e)
                {
                    logger.LogWarning("[FontReplace] 获取 LocaleManager 实例失败: " + e);
                    return null;
                }
            }

            public static string GetCurrentLanguage(LocalizationManager localeManager)
            {
                if (TryGetNamedString(
                    localeManager,
                    ref s_currentLanguageMember,
                    new[] { "Culture", "String_0", "CurrentLanguage", "Language", "Locale", "_culture", "string_2" },
                    out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }

                return EnglishLocaleKey;
            }

            public static TMP_FontAsset? TryGetLocaleFont(LocalizationManager localeManager, string locale)
            {
#if IL2CPP
                var map = localeManager._languageSpecificFallBacks;
                return map != null && map.TryGetValue(locale, out var font) ? font : null;
#else
                var map = GetLocaleFontMap(localeManager);
                return map != null && map.TryGetValue(locale, out var font) ? font : null;
#endif
            }

            public static Action? TrySubscribeLocaleUpdate(
                LocalizationManager localeManager,
                Action callback,
                ManualLogSource logger)
            {
                try
                {
#if IL2CPP
                    Il2CppSystem.Action nativeCallback = callback;
                    var nativeUnsubscribe = localeManager.AddLocaleUpdateListener(nativeCallback);
                    if (nativeUnsubscribe == null)
                    {
                        return null;
                    }

                    return () =>
                    {
                        nativeUnsubscribe.Invoke();
                        GC.KeepAlive(nativeCallback);
                    };
#else
                    var method = localeManager.GetType().GetMethod(
                        "AddLocaleUpdateListener",
                        AnyInstance,
                        null,
                        new[] { typeof(Action) },
                        null);
                    return method?.Invoke(localeManager, new object[] { callback }) as Action;
#endif
                }
                catch (Exception e)
                {
                    logger.LogWarning("[FontReplace] 订阅语言更新事件失败: " + e);
                    return null;
                }
            }

#if !IL2CPP
            private static IDictionary<string, TMP_FontAsset>? GetLocaleFontMap(LocalizationManager localeManager)
            {
                if (s_fontMapMember == null)
                {
                    var type = localeManager.GetType();
                    foreach (var name in new[] { "_languageSpecificFallBacks", "Dictionary_1", "dictionary_1" })
                    {
                        var field = type.GetField(name, AnyInstance);
                        if (field != null && typeof(IDictionary<string, TMP_FontAsset>).IsAssignableFrom(field.FieldType))
                        {
                            s_fontMapMember = field;
                            break;
                        }

                        var property = type.GetProperty(name, AnyInstance);
                        if (property != null && property.CanRead && property.GetIndexParameters().Length == 0 &&
                            typeof(IDictionary<string, TMP_FontAsset>).IsAssignableFrom(property.PropertyType))
                        {
                            s_fontMapMember = property;
                            break;
                        }
                    }

                    if (s_fontMapMember == null)
                    {
                        foreach (var field in type.GetFields(AnyInstance))
                        {
                            if (typeof(IDictionary<string, TMP_FontAsset>).IsAssignableFrom(field.FieldType))
                            {
                                s_fontMapMember = field;
                                break;
                            }
                        }
                    }
                }

                if (s_fontMapMember is FieldInfo fieldInfo)
                {
                    return fieldInfo.GetValue(localeManager) as IDictionary<string, TMP_FontAsset>;
                }

                if (s_fontMapMember is PropertyInfo propertyInfo)
                {
                    return propertyInfo.GetValue(localeManager, null) as IDictionary<string, TMP_FontAsset>;
                }

                return null;
            }
#endif

            private static bool TryGetNamedString(
                object instance,
                ref MemberInfo? cachedMember,
                string[] names,
                out string value)
            {
                value = string.Empty;
                try
                {
                    var type = instance.GetType();
                    if (cachedMember == null)
                    {
                        for (int i = 0; i < names.Length; i++)
                        {
                            var property = type.GetProperty(names[i], AnyInstance);
                            if (property != null && property.PropertyType == typeof(string) &&
                                property.CanRead && property.GetIndexParameters().Length == 0)
                            {
                                cachedMember = property;
                                break;
                            }

                            var field = type.GetField(names[i], AnyInstance);
                            if (field != null && field.FieldType == typeof(string))
                            {
                                cachedMember = field;
                                break;
                            }
                        }
                    }

                    if (cachedMember is PropertyInfo propertyInfo)
                    {
                        value = propertyInfo.GetValue(instance, null) as string ?? string.Empty;
                        return true;
                    }

                    if (cachedMember is FieldInfo fieldInfo)
                    {
                        value = fieldInfo.GetValue(instance) as string ?? string.Empty;
                        return true;
                    }
                }
                catch
                {
                    // 调用方会使用英文作为安全回退。
                }

                return false;
            }
        }
    }
}
