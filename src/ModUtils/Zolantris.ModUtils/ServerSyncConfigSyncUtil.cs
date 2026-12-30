// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
#if !UNITY_RUNTIME && !UNITY_EDITOR
using ServerSync;
#endif
namespace Zolantris.ModUtils
{
  public static class ServerSyncConfigSyncUtil
  {
    private static readonly HashSet<ConfigEntryBase> RegisteredEntries = new();
    private static readonly HashSet<string> NullSyncRegisteredKeys = new();

#if !UNITY_RUNTIME && !UNITY_EDITOR
    private static readonly ConditionalWeakTable<ConfigSync, HashSet<string>> RegisteredKeysBySync = new();

    public static Action<ConfigSync, Type, ConfigEntryBase> AddConfigEntryAction = DefaultAddConfigEntry;

    private static void DefaultAddConfigEntry(ConfigSync sync, Type genericArg, ConfigEntryBase entry)
    {
      if (sync == null) return;
      typeof(ConfigSync).GetMethod(nameof(ConfigSync.AddConfigEntry))!.MakeGenericMethod(genericArg)
        .Invoke(sync, new object[] { entry });
    }

    public static void ResetForTesting()
    {
      RegisteredEntries.Clear();
      NullSyncRegisteredKeys.Clear();
      AddConfigEntryAction = DefaultAddConfigEntry;
    }

    internal static bool ShouldSynchronizeEntry(ConfigEntryBase entry)
    {
      var tags = entry?.Description?.Tags;
      if (tags == null) return true;

      foreach (var tag in tags)
      {
        if (tag is ConfigHelpers.UiMetaTag uiMeta)
        {
          return uiMeta.Synchronized;
        }

        if (tag is BepInExConfigUtils.BepInExConfigSettings.UiMetaTag utilMeta)
        {
          return utilMeta.Synchronized;
        }
      }

      return true;
    }

    /// <summary>
    /// Clears Jotunn's <c>IsAdminOnly</c> flag on entries managed by ServerSync so Jotunn's
    /// SynchronizationManager does not double-sync or conflict with ServerSync on the same entry.
    /// </summary>
    internal static void DisableJotunnAdminSyncTag(ConfigEntryBase entry)
    {
      var tags = entry?.Description?.Tags;
      if (tags == null) return;

      foreach (var tag in tags)
      {
        if (tag == null) continue;
        var tagType = tag.GetType();
        if (tagType.Name != "ConfigurationManagerAttributes") continue;

        var prop = tagType.GetProperty("IsAdminOnly", BindingFlags.Public | BindingFlags.Instance);
        if (prop != null && prop.CanWrite &&
            (prop.PropertyType == typeof(bool) || prop.PropertyType == typeof(bool?)))
        {
          prop.SetValue(tag, false, null);
          continue;
        }

        var field = tagType.GetField("IsAdminOnly", BindingFlags.Public | BindingFlags.Instance);
        if (field != null &&
            (field.FieldType == typeof(bool) || field.FieldType == typeof(bool?)))
        {
          field.SetValue(tag, false);
        }
      }
    }

    public static void RegisterAllConfigEntries(ConfigSync sync, Type configType)
    {
      if (configType == null) return;

      var registeredKeys = sync != null
        ? RegisteredKeysBySync.GetOrCreateValue(sync)
        : NullSyncRegisteredKeys;

      const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;

      foreach (var field in configType.GetFields(flags))
      {
        TryRegisterMemberValue(sync, configType, field.Name, field.GetValue(null), registeredKeys);
      }

      foreach (var prop in configType.GetProperties(flags))
      {
        if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
        var getter = prop.GetGetMethod(false);
        if (getter == null || !getter.IsStatic) continue;

        TryRegisterMemberValue(sync, configType, prop.Name, prop.GetValue(null, null), registeredKeys);
      }
    }

    private static void TryRegisterMemberValue(
      ConfigSync sync,
      Type configType,
      string memberName,
      object value,
      HashSet<string> registeredKeys)
    {
      if (value is ConfigEntryBase entry)
      {
        TryRegisterSingleEntry(sync, configType, memberName, entry, registeredKeys);
        return;
      }

      if (value is IDictionary dict)
      {
        foreach (DictionaryEntry item in dict)
        {
          if (item.Value is ConfigEntryBase dictEntry)
          {
            TryRegisterSingleEntry(sync, configType, $"{memberName}[{item.Key}]", dictEntry, registeredKeys);
          }
        }
      }
    }

    private static void TryRegisterSingleEntry(
      ConfigSync sync,
      Type configType,
      string memberName,
      ConfigEntryBase entry,
      HashSet<string> registeredKeys)
    {
      if (entry == null) return;

      var key = $"{entry.Definition.Section}.{entry.Definition.Key}";

      if (!ShouldSynchronizeEntry(entry))
      {
        LoggerProvider.LogDebug($"[ServerSync] Skipped client-only config: {key}");
        return;
      }

      if (!RegisteredEntries.Add(entry))
      {
        LoggerProvider.LogWarning(
          $"[ServerSync] DUPLICATE ConfigEntry instance skipped: {key} (Member: {memberName}, Type: {configType.FullName})");
        return;
      }

      if (!registeredKeys.Add(key))
      {
        LoggerProvider.LogWarning(
          $"[ServerSync] DUPLICATE Config key skipped: {key} (Member: {memberName}, Type: {configType.FullName})");
        return;
      }

      var entryType = entry.GetType();
      if (entryType.IsGenericType && entryType.GetGenericTypeDefinition() == typeof(ConfigEntry<>))
      {
        var genericArg = entryType.GetGenericArguments()[0];
        if (!IsServerSyncSupportedType(genericArg))
        {
          LoggerProvider.LogError(
            $"[ServerSync] Skipped unsupported config type '{genericArg.FullName}' for {key}. " +
            "ServerSync cannot deserialize KeyboardShortcut or array-backed structs and would abort the entire mod sync packet. " +
            "Mark this entry as client-only (isSynchronized: false).");
          return;
        }

        DisableJotunnAdminSyncTag(entry);
        AddConfigEntryAction(sync, genericArg, entry);
        LoggerProvider.LogDebug($"[ServerSync] Registered config: {key}");
      }
      else
      {
        LoggerProvider.LogWarning($"[ServerSync] Skipped non-generic config entry: {key}");
      }
    }

    /// <summary>
    /// ServerSync's <c>ReadValueWithTypeFromZPackage</c> serializes structs field-by-field and falls back
    /// to <c>ZRpc.Deserialize</c> + <c>Enumerable.First()</c> for array fields such as
    /// <see cref="KeyboardShortcut"/>'s <c>KeyCode[]</c>, which throws and aborts the entire mod sync packet.
    /// </summary>
    public static bool IsServerSyncSupportedType(Type type)
    {
      if (type == null || type.IsArray) return false;
      if (type.IsPrimitive || type.IsEnum || type == typeof(string)) return true;
      if (!type.IsValueType) return true;

      if (type == typeof(KeyboardShortcut)) return false;

      foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
      {
        if (field.FieldType.IsArray)
        {
          return false;
        }
      }

      return true;
    }
#endif
  }
}