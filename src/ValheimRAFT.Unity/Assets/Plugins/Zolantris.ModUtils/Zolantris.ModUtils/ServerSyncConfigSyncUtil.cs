// ReSharper disable ArrangeNamespaceBody
// ReSharper disable NamespaceStyle

using System;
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

      foreach (var field in configType.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
      {
        if (field.GetValue(null) is not ConfigEntryBase entry) continue;

        var key = $"{entry.Definition.Section}.{entry.Definition.Key}";

        if (!ShouldSynchronizeEntry(entry))
        {
          LoggerProvider.LogDebug($"[ServerSync] Skipped client-only config: {key}");
          continue;
        }

        if (!RegisteredEntries.Add(entry))
        {
          LoggerProvider.LogWarning(
            $"[ServerSync] DUPLICATE ConfigEntry instance skipped: {key} (Field: {field.Name}, Type: {configType.FullName})");
          continue;
        }

        if (!registeredKeys.Add(key))
        {
          LoggerProvider.LogWarning(
            $"[ServerSync] DUPLICATE Config key skipped: {key} (Field: {field.Name}, Type: {configType.FullName})");
          continue;
        }

        var entryType = entry.GetType();
        if (entryType.IsGenericType && entryType.GetGenericTypeDefinition() == typeof(ConfigEntry<>))
        {
          DisableJotunnAdminSyncTag(entry);
          var genericArg = entryType.GetGenericArguments()[0];
          AddConfigEntryAction(sync, genericArg, entry);
          LoggerProvider.LogDebug($"[ServerSync] Registered config: {key}");
        }
        else
        {
          LoggerProvider.LogWarning($"[ServerSync] Skipped non-generic config entry: {key}");
        }
      }
    }
#endif
  }
}