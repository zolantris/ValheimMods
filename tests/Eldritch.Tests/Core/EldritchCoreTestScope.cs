using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx.Logging;
using Eldritch.Core;
using Eldritch.Core.Nav;
using HarmonyLib;
using NUnity;
using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Tests.Core;

internal sealed class EldritchCoreTestScope : IDisposable
{
  private static readonly FieldInfo PathfindingShimField =
    AccessTools.Field(typeof(Eldritch.Core.Nav.Pathfinding), "_shim")!;

  private static int _nextFakePtr = 0x20000;

  private readonly object? _prevPathfindingShim;
  private readonly AssetBundle _prevEntryBundle;
  private readonly Action<LogLevel, string>? _prevFallbackLogSink;
  private readonly LogLevel _prevActiveLogLevel;
  private readonly Func<float> _prevTimeProvider;
  private readonly XenoHuntBehaviorConfigSnapshot _prevHuntConfig;

  public UnityTestHarness Unity { get; }
  public UnityRenderingHarnessModule Rendering { get; }
  public UnityMathAndHierarchyModule Math { get; }
  public Harmony Harmony { get; }

  public EldritchCoreTestScope(string harmonyId)
  {
    Rendering = new UnityRenderingHarnessModule();
    Math = new UnityMathAndHierarchyModule();
    Unity = new UnityTestHarness()
      .UseModule(Rendering)
      .UseModule(Math);
    Harmony = new Harmony(harmonyId);

    _prevPathfindingShim = PathfindingShimField.GetValue(null);
    _prevEntryBundle = Entry.assetBundle;
    _prevFallbackLogSink = LoggerProvider.FallbackLogSink;
    _prevActiveLogLevel = LoggerProvider.ActiveLogLevel;
    _prevTimeProvider = LoggerProvider.TimeProvider;
    _prevHuntConfig = XenoHuntBehaviorConfigSnapshot.Capture(XenoDroneConfig.xenoHuntBehaviorConfig);
  }

  public static T CreateUninitialized<T>() where T : class
  {
    return (T)FormatterServices.GetUninitializedObject(typeof(T));
  }

  public static void MarkNativeAlive(UnityEngine.Object obj)
  {
    var cachedPtrField = AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr");
    cachedPtrField?.SetValue(obj, new IntPtr(System.Threading.Interlocked.Increment(ref _nextFakePtr)));
  }

  public static void SetField(object target, string fieldName, object? value)
  {
    var field = AccessTools.Field(target.GetType(), fieldName)
      ?? throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    field.SetValue(target, value);
  }

  public static T? GetField<T>(object target, string fieldName)
  {
    var field = AccessTools.Field(target.GetType(), fieldName)
      ?? throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
    return (T?)field.GetValue(target);
  }

  public static Type AnimatorType => typeof(Animator);

  public static Type AnimatorStateInfoType => typeof(AnimatorStateInfo);

  public void PatchStrip(MethodBase? target, HarmonyMethod prefix)
  {
    if (target == null) return;
    Harmony.Patch(
      target,
      prefix: prefix,
      transpiler: new HarmonyMethod(typeof(EldritchCoreTestScope), nameof(StripOriginalBody)));
  }

  public static void ClearPathfindingShim()
  {
    PathfindingShimField.SetValue(null, Activator.CreateInstance(
      typeof(Pathfinding).GetNestedType("NullShim", BindingFlags.NonPublic)!,
      nonPublic: true));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> instructions,
    MethodBase original,
    ILGenerator il)
  {
    if (original is MethodInfo mi && mi.ReturnType != typeof(void))
    {
      if (mi.ReturnType.IsValueType)
      {
        var local = il.DeclareLocal(mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloca, local);
        yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
        yield return new CodeInstruction(OpCodes.Ldloc, local);
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  public void Dispose()
  {
    Harmony.UnpatchAll(Harmony.Id);

    PathfindingShimField.SetValue(null, _prevPathfindingShim);
    Entry.assetBundle = _prevEntryBundle;
    LoggerProvider.FallbackLogSink = _prevFallbackLogSink;
    LoggerProvider.ActiveLogLevel = _prevActiveLogLevel;
    LoggerProvider.TimeProvider = _prevTimeProvider;
    _prevHuntConfig.Restore(XenoDroneConfig.xenoHuntBehaviorConfig);

    Unity.Dispose();
  }

  private sealed class XenoHuntBehaviorConfigSnapshot
  {
    private readonly Dictionary<FieldInfo, object?> _values = new();

    public static XenoHuntBehaviorConfigSnapshot Capture(XenoHuntBehaviorConfig config)
    {
      var snap = new XenoHuntBehaviorConfigSnapshot();
      foreach (var field in typeof(XenoHuntBehaviorConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
      {
        snap._values[field] = field.GetValue(config);
      }
      return snap;
    }

    public void Restore(XenoHuntBehaviorConfig config)
    {
      foreach (var kv in _values)
      {
        kv.Key.SetValue(config, kv.Value);
      }
    }
  }
}
