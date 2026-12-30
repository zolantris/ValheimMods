using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using ServerSync;

namespace ValheimMods.TestKit;

/// <summary>
/// Creates headless <see cref="ConfigSync"/> instances whose internal collections are
/// initialized so real <see cref="ConfigSync.AddConfigEntry{T}"/> calls succeed under
/// <c>dotnet test</c> without running ServerSync's Valheim <c>ZNet</c> static patches.
/// </summary>
public static class ServerSyncTestHelper
{
  private static readonly object PatchLock = new();
  private static bool _staticInitsPatched;
  private static Harmony? _staticInitHarmony;

  private static bool Skip() => false;

  public static void EnsureStaticInitializersPatched()
  {
    lock (PatchLock)
    {
      if (_staticInitsPatched) return;
      _staticInitsPatched = true;
      _staticInitHarmony = new Harmony("valheimmods.testkit.serversync.staticinits");
      var skip = new HarmonyMethod(typeof(ServerSyncTestHelper), nameof(Skip));

      var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
      PatchPrefixCompat(_staticInitHarmony, vcType?.TypeInitializer, skip);
      PatchPrefixCompat(_staticInitHarmony, typeof(ConfigSync).TypeInitializer, skip);
    }
  }

  private static void PatchPrefixCompat(Harmony harmony, MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null) return;
    var patchMethod = typeof(Harmony).GetMethod(nameof(Harmony.Patch), BindingFlags.Public | BindingFlags.Instance);
    if (patchMethod == null) return;
    var parameters = patchMethod.GetParameters();
    var args = new object?[parameters.Length];
    args[0] = target;
    args[1] = prefix;
    patchMethod.Invoke(harmony, args);
  }

  public static ConfigSync CreateHeadlessConfigSync(string name = "TestMod")
  {
    EnsureStaticInitializersPatched();
    var sync = (ConfigSync)RuntimeHelpers.GetUninitializedObject(typeof(ConfigSync));
    InitializeHeadlessFields(sync, name);
    return sync;
  }

  public static void InitializeHeadlessFields(ConfigSync sync, string? name = null)
  {
    const BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    if (name != null)
    {
      typeof(ConfigSync).GetField("Name", instanceFlags)?.SetValue(sync, name);
      typeof(ConfigSync).GetField("DisplayName", instanceFlags)?.SetValue(sync, name);
    }
    typeof(ConfigSync).GetField("isSourceOfTruth", instanceFlags)?.SetValue(sync, true);

    InitializeFieldWithDefaultCtor(sync, "allConfigs");
    InitializeFieldWithDefaultCtor(sync, "allCustomValues");
    InitializeFieldWithDefaultCtor(sync, "configValueCache");
    InitializeFieldWithDefaultCtor(sync, "cacheExpirations");
  }

  public static IReadOnlyList<ConfigEntryBase> GetRegisteredConfigEntries(ConfigSync sync)
  {
    var field = typeof(ConfigSync).GetField("allConfigs", BindingFlags.Instance | BindingFlags.NonPublic);
    var result = new List<ConfigEntryBase>();
    if (field?.GetValue(sync) is not IEnumerable collection) return result;

    var ownBaseType = typeof(ConfigSync).Assembly.GetType("ServerSync.OwnConfigEntryBase");
    var baseConfigProp = ownBaseType?.GetProperty("BaseConfig", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    foreach (var item in collection)
    {
      if (item == null) continue;
      var prop = baseConfigProp ?? item.GetType().GetProperty("BaseConfig", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (prop?.GetValue(item) is ConfigEntryBase entry)
      {
        result.Add(entry);
      }
    }

    return result;
  }

  private static void InitializeFieldWithDefaultCtor(ConfigSync sync, string fieldName)
  {
    var field = typeof(ConfigSync).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
    if (field == null) return;
    if (field.GetValue(sync) != null) return;
    var instance = Activator.CreateInstance(field.FieldType);
    field.SetValue(sync, instance);
  }
}
