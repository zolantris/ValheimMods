using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using PowerSystem.Config;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using UnityEngine;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerTransferVisualPoolTests
{
  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class LineExtraState
  {
    public LineTextureMode TextureMode = LineTextureMode.Stretch;
    public LineAlignment Alignment = LineAlignment.View;
    public int NumCornerVertices;
    public int NumCapVertices;
    public AnimationCurve? WidthCurve;
  }

  private static readonly FieldInfo PoolInstanceField =
    typeof(PowerTransferVisualPool).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly Dictionary<LineRenderer, LineExtraState> LineExtras = new(RefEq<LineRenderer>.Instance);
  private static readonly List<string> ShaderFindCalls = new();

  private static int _fakeRaycastHits;
  private static bool _returnNullCustomBeamShader;
  private static bool _returnNullAllShaders;
  private static bool _invokeResolvePairSnapped;

  private UnityTestHarness _harness = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;
  private string _cfgPath = string.Empty;
  private Dictionary<string, ConfigEntryBase?> _prevConfigSnapshot = null!;
  private HashSet<string> _boundKeys = null!;
  private List<string> _prevBoundKeys = null!;
  private PowerTransferVisualPool? _prevInstance;
  private Func<Material?>? _prevPoolBeamProvider;
  private Func<Material?>? _prevHostBeamProvider;

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _rendering = new UnityRenderingHarnessModule();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harness.UseModule(_rendering);
    _harness.Registry.DeltaTime = 0.05f;

    _harmony = new Harmony($"test.powersystem.transferpool.{Guid.NewGuid():N}");

    LineExtras.Clear();
    ShaderFindCalls.Clear();
    _fakeRaycastHits = 0;
    _returnNullCustomBeamShader = false;
    _returnNullAllShaders = false;
    _invokeResolvePairSnapped = false;

    _prevInstance = (PowerTransferVisualPool?)PoolInstanceField.GetValue(null);
    PoolInstanceField.SetValue(null, null);
    _prevPoolBeamProvider = PowerTransferVisualPool.BeamMaterialProvider;
    _prevHostBeamProvider = PowerRuntimeHost.BeamMaterialProvider;
    PowerTransferVisualPool.BeamMaterialProvider = null;
    PowerRuntimeHost.BeamMaterialProvider = null;

    _prevConfigSnapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(PowerSystemConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        _prevConfigSnapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }

    _cfgPath = Path.Combine(Path.GetTempPath(), $"ps_vpool_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    _boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(_boundKeys);
    _boundKeys.Clear();
    new PowerSystemConfig().OnBindConfig(cfg);

    PatchBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    var active = (PowerTransferVisualPool?)PoolInstanceField.GetValue(null);
    if (active != null)
    {
      InvokeLifecycle(active, "OnDestroy");
      if (active.gameObject != null)
      {
        UnityEngine.Object.Destroy(active.gameObject);
      }
    }

    PoolInstanceField.SetValue(null, _prevInstance);
    PowerTransferVisualPool.BeamMaterialProvider = _prevPoolBeamProvider;
    PowerRuntimeHost.BeamMaterialProvider = _prevHostBeamProvider;

    LineExtras.Clear();
    ShaderFindCalls.Clear();

    _boundKeys.Clear();
    foreach (var k in _prevBoundKeys) _boundKeys.Add(k);
    foreach (var kvp in _prevConfigSnapshot)
    {
      typeof(PowerSystemConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    }

    if (!string.IsNullOrEmpty(_cfgPath) && File.Exists(_cfgPath))
    {
      File.Delete(_cfgPath);
    }

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
    EitrTransferBeamController.ResetRuntimeBeamRenderQueue();
  }

  private void PatchBoundaries()
  {
    TryPatch(
      AccessTools.Method(typeof(Shader), nameof(Shader.Find), new[] { typeof(string) }),
      nameof(Shader_Find_Filter));
    TryPatch(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      nameof(LayerMask_GetMask));
    TryPatch(
      AccessTools.Method(typeof(Physics), nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int) }),
      nameof(Physics_RaycastNonAlloc));

    // MaterialPropertyBlock
    TryPatch(AccessTools.Constructor(typeof(MaterialPropertyBlock)), nameof(NoOp));
    TryPatch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetColor), new[] { typeof(int), typeof(Color) }), nameof(NoOp));
    TryPatch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetVector), new[] { typeof(int), typeof(Vector4) }), nameof(NoOp));
    TryPatch(AccessTools.Method(typeof(MaterialPropertyBlock), nameof(MaterialPropertyBlock.SetFloat), new[] { typeof(int), typeof(float) }), nameof(NoOp));
    TryPatch(AccessTools.Method(typeof(Renderer), nameof(Renderer.SetPropertyBlock), new[] { typeof(MaterialPropertyBlock) }), nameof(NoOp));

    // LineRenderer extras used by EitrTransferBeamController
    TryPatch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(Lr_GetTextureMode));
    TryPatch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.textureMode)), nameof(Lr_SetTextureMode));
    TryPatch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(Lr_GetAlignment));
    TryPatch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.alignment)), nameof(Lr_SetAlignment));
    TryPatch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(Lr_GetNumCornerVertices));
    TryPatch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCornerVertices)), nameof(Lr_SetNumCornerVertices));
    TryPatch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(Lr_GetNumCapVertices));
    TryPatch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.numCapVertices)), nameof(Lr_SetNumCapVertices));
    TryPatch(AccessTools.PropertyGetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(Lr_GetWidthCurve));
    TryPatch(AccessTools.PropertySetter(typeof(LineRenderer), nameof(LineRenderer.widthCurve)), nameof(Lr_SetWidthCurve));
    TryPatch(AccessTools.Constructor(typeof(AnimationCurve), new[] { typeof(Keyframe[]) }), nameof(NoOp));

    // PowerPylon.ResolveVisualPair seam to test snapped vs fallback branches cleanly
    TryPatch(
      AccessTools.Method(
        typeof(PowerPylon),
        nameof(PowerPylon.ResolveVisualPair),
        new[]
        {
          typeof(Vector3),
          typeof(Vector3),
          typeof(Vector3).MakeByRefType(),
          typeof(Vector3).MakeByRefType(),
          typeof(Vector3).MakeByRefType(),
          typeof(Vector3).MakeByRefType(),
          typeof(float)
        }),
      nameof(PowerPylon_ResolveVisualPair));

    // Support [RequireComponent(typeof(LineRenderer))] when adding EitrTransferBeamController
    var addCompInternal = AccessTools.Method(typeof(GameObject), "Internal_AddComponentWithType", new[] { typeof(Type) });
    if (addCompInternal != null)
    {
      _harmony.Patch(addCompInternal, postfix: new HarmonyMethod(typeof(PowerTransferVisualPoolTests), nameof(Go_AddComponentPostfix)));
    }
    var addCompPublic = AccessTools.Method(typeof(GameObject), nameof(GameObject.AddComponent), new[] { typeof(Type) });
    if (addCompPublic != null)
    {
      _harmony.Patch(addCompPublic, postfix: new HarmonyMethod(typeof(PowerTransferVisualPoolTests), nameof(Go_AddComponentPostfix)));
    }
  }

  private void TryPatch(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowerTransferVisualPoolTests), prefixName));
    }
  }

  private static bool NoOp() => false;

  [HarmonyPriority(Priority.First)]
  private static bool Shader_Find_Filter(string __0, ref Shader? __result)
  {
    ShaderFindCalls.Add(__0);
    if (_returnNullAllShaders || (_returnNullCustomBeamShader && __0 == "Custom/EitrTransferBeam"))
    {
      __result = null;
      return false;
    }

    return true;
  }

  private static bool LayerMask_GetMask(ref int __result)
  {
    __result = 1 << 10;
    return false;
  }

  private static bool Physics_RaycastNonAlloc(ref int __result)
  {
    __result = _fakeRaycastHits;
    return false;
  }

  private static LineExtraState GetLineExtra(LineRenderer lr)
  {
    if (!LineExtras.TryGetValue(lr, out var state))
    {
      state = new LineExtraState();
      LineExtras[lr] = state;
    }

    return state;
  }

  private static bool Lr_GetTextureMode(LineRenderer __instance, ref LineTextureMode __result) { __result = GetLineExtra(__instance).TextureMode; return false; }
  private static bool Lr_SetTextureMode(LineRenderer __instance, LineTextureMode __0) { GetLineExtra(__instance).TextureMode = __0; return false; }
  private static bool Lr_GetAlignment(LineRenderer __instance, ref LineAlignment __result) { __result = GetLineExtra(__instance).Alignment; return false; }
  private static bool Lr_SetAlignment(LineRenderer __instance, LineAlignment __0) { GetLineExtra(__instance).Alignment = __0; return false; }
  private static bool Lr_GetNumCornerVertices(LineRenderer __instance, ref int __result) { __result = GetLineExtra(__instance).NumCornerVertices; return false; }
  private static bool Lr_SetNumCornerVertices(LineRenderer __instance, int __0) { GetLineExtra(__instance).NumCornerVertices = __0; return false; }
  private static bool Lr_GetNumCapVertices(LineRenderer __instance, ref int __result) { __result = GetLineExtra(__instance).NumCapVertices; return false; }
  private static bool Lr_SetNumCapVertices(LineRenderer __instance, int __0) { GetLineExtra(__instance).NumCapVertices = __0; return false; }
  private static bool Lr_GetWidthCurve(LineRenderer __instance, ref AnimationCurve? __result) { __result = GetLineExtra(__instance).WidthCurve; return false; }
  private static bool Lr_SetWidthCurve(LineRenderer __instance, AnimationCurve? __0) { GetLineExtra(__instance).WidthCurve = __0; return false; }

  private static bool PowerPylon_ResolveVisualPair(
    Vector3 fromWorldPosition,
    Vector3 toWorldPosition,
    out Vector3 resolvedFrom,
    out Vector3 resolvedTo,
    out Vector3 fromDirection,
    out Vector3 toDirection)
  {
    if (_invokeResolvePairSnapped)
    {
      resolvedFrom = fromWorldPosition + Vector3.up * 2f;
      resolvedTo = toWorldPosition + Vector3.up * 2f;
    }
    else
    {
      resolvedFrom = fromWorldPosition;
      resolvedTo = toWorldPosition;
    }

    fromDirection = Vector3.up;
    toDirection = Vector3.up;
    return false;
  }

  private static void Go_AddComponentPostfix(GameObject __instance, Type __0)
  {
    if (__0.FullName == "Zolantris.ModUtils.EitrTransferBeamController" &&
        __instance.GetComponent<LineRenderer>() == null)
    {
      __instance.AddComponent<LineRenderer>();
    }
  }

  private static void InvokeLifecycle(object component, string methodName)
  {
    component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);
  }

  private static bool InvokeIsSegmentBlocked(PowerTransferVisualPool pool, Vector3 from, Vector3 to)
  {
    var method = typeof(PowerTransferVisualPool).GetMethod("IsSegmentBlocked", BindingFlags.Instance | BindingFlags.NonPublic)!;
    return (bool)method.Invoke(pool, new object[] { from, to })!;
  }

  private PowerTransferVisualPool CreateAwakenedPool()
  {
    var go = new GameObject("PowerPoolTest");
    var pool = go.AddComponent<PowerTransferVisualPool>();
    if (pool.transform.childCount == 0)
    {
      InvokeLifecycle(pool, "Awake");
    }
    return pool;
  }

  [Test]
  public void Awake_WithProvidedMaterialAt3500Or3000_ClonesToOwnedMaterialAt3001_AndDestroysOnDestroy()
  {
    var sourceMat = new Material(Shader.Find("Custom/EitrTransferBeam")) { renderQueue = 3500 };
    PowerTransferVisualPool.BeamMaterialProvider = () => sourceMat;

    var pool = CreateAwakenedPool();
    var ownedField = typeof(PowerTransferVisualPool).GetField("_ownedOverlayMaterial", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var ownedMat = (Material?)ownedField.GetValue(pool);
    var firstBeamLr = pool.transform.GetChild(0).GetComponent<LineRenderer>()!;

    Assert.Multiple(() =>
    {
      Assert.That(PowerTransferVisualPool.Instance, Is.SameAs(pool));
      Assert.That(pool.transform.childCount, Is.EqualTo(48));
      Assert.That(ownedMat, Is.Not.Null);
      Assert.That(ownedMat, Is.Not.SameAs(sourceMat));
      Assert.That(ownedMat!.renderQueue, Is.EqualTo(EitrTransferBeamController.DefaultBeamRenderQueue));
      Assert.That(ownedMat.renderQueue, Is.EqualTo(EitrTransferBeamController.BeamRenderQueue));
      Assert.That(firstBeamLr.sharedMaterial, Is.SameAs(ownedMat));
      Assert.That(firstBeamLr.sortingOrder, Is.EqualTo(EitrTransferBeamController.BeamSortingOrder));
    });

    // Live runtime queue update propagates immediately to owned material and pooled LineRenderer
    EitrTransferBeamController.SetRuntimeBeamRenderQueue(3001);
    Assert.Multiple(() =>
    {
      Assert.That(ownedMat!.renderQueue, Is.EqualTo(3001));
      Assert.That(firstBeamLr.sharedMaterial!.renderQueue, Is.EqualTo(3001));
    });

    InvokeLifecycle(pool, "OnDestroy");
    // After OnDestroy, event handler is unsubscribed and does not mutate destroyed material
    EitrTransferBeamController.SetRuntimeBeamRenderQueue(2950);
    Assert.Multiple(() =>
    {
      Assert.That(ownedMat == null, Is.True);
      Assert.That(ownedField.GetValue(pool), Is.Null);
      Assert.That(PowerTransferVisualPool.Instance, Is.Null);
    });
  }

  [Test]
  public void Awake_WithNullProvider_FallsBackToShaderAt3001_AndHandlesMissingShaders()
  {
    _returnNullCustomBeamShader = true;
    var pool = CreateAwakenedPool();
    var ownedField = typeof(PowerTransferVisualPool).GetField("_ownedOverlayMaterial", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var ownedMat = (Material?)ownedField.GetValue(pool);

    Assert.Multiple(() =>
    {
      Assert.That(ShaderFindCalls, Does.Contain("Custom/EitrTransferBeam"));
      Assert.That(ShaderFindCalls, Does.Contain("Sprites/Default"));
      Assert.That(ownedMat, Is.Not.Null);
      Assert.That(ownedMat!.renderQueue, Is.EqualTo(EitrTransferBeamController.DefaultBeamRenderQueue));
    });

    InvokeLifecycle(pool, "OnDestroy");

    // When both shaders return null, pool still initializes cleanly with null material
    _returnNullCustomBeamShader = false;
    _returnNullAllShaders = true;
    var poolNoShader = CreateAwakenedPool();
    EitrTransferBeamController.SetRuntimeBeamRenderQueue(3001);
    Assert.Multiple(() =>
    {
      Assert.That(ownedField.GetValue(poolNoShader), Is.Null);
      Assert.That(poolNoShader.transform.childCount, Is.EqualTo(48));
    });
  }

  [Test]
  public void Awake_DuplicateSingleton_DestroysDuplicateWithoutReplacingInstance()
  {
    var primary = CreateAwakenedPool();
    var dupGo = new GameObject("DuplicatePowerPool");
    var dup = dupGo.AddComponent<PowerTransferVisualPool>();
    if (dupGo != null)
    {
      InvokeLifecycle(dup, "Awake");
    }

    Assert.Multiple(() =>
    {
      Assert.That(PowerTransferVisualPool.Instance, Is.SameAs(primary));
      Assert.That(dupGo == null, Is.True);
    });
  }

  [Test]
  public void EnsureInstance_CreatesAndCachesSingleton_AndRefreshPresetsFromConfigUpdatesCache()
  {
    var first = PowerTransferVisualPool.EnsureInstance();
    var second = PowerTransferVisualPool.EnsureInstance();

    Assert.Multiple(() =>
    {
      Assert.That(first, Is.Not.Null);
      Assert.That(second, Is.SameAs(first));
      Assert.That(PowerTransferVisualPool.Instance, Is.SameAs(first));
    });

    PowerSystemConfig.PowerTransferBeam_WidthScale.Value = 2.0f;
    first.RefreshPresetsFromConfig();
    var chargePreset = (EitrTransferBeamConfig)typeof(PowerTransferVisualPool)
      .GetField("_chargePreset", BindingFlags.Instance | BindingFlags.NonPublic)!
      .GetValue(first)!;
    Assert.That(chargePreset.StartWidth, Is.EqualTo(EitrTransferBeamConfig.CreatePowerChargePreset().StartWidth * 2.0f).Within(0.001f));
  }

  [Test]
  public void EnqueueTransferEvents_GuardsDisabledNullEmpty_HandlesSnappedAndFallback_AndExhaustsPool()
  {
    var pool = CreateAwakenedPool();

    PowerSystemConfig.PowerTransferBeam_Enabled.Value = false;
    pool.EnqueueTransferEvents(new[] { new PowerTransferVisualEvent(Vector3.zero, Vector3.right * 4f, true, 5f) });
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.False);

    PowerSystemConfig.PowerTransferBeam_Enabled.Value = true;
    pool.EnqueueTransferEvents(null!);
    pool.EnqueueTransferEvents(Array.Empty<PowerTransferVisualEvent>());
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.False);

    // Unsnapped fallback branch + charge & drain presets
    _invokeResolvePairSnapped = false;
    pool.EnqueueTransferEvents(new[]
    {
      new PowerTransferVisualEvent(Vector3.zero, new Vector3(4f, 0f, 0f), isChargingVehicle: true, 10f),
      new PowerTransferVisualEvent(Vector3.zero, new Vector3(0f, 0f, 4f), isChargingVehicle: false, 5f)
    });
    Assert.Multiple(() =>
    {
      Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.True);
      Assert.That(pool.transform.GetChild(1).gameObject.activeSelf, Is.True);
    });

    // Snapped branch + pool exhaustion
    _invokeResolvePairSnapped = true;
    var many = new PowerTransferVisualEvent[60];
    for (var i = 0; i < many.Length; i++)
    {
      many[i] = new PowerTransferVisualEvent(Vector3.zero, new Vector3(3f, 0f, 0f), isChargingVehicle: i % 2 == 0, 1f);
    }
    pool.EnqueueTransferEvents(many);
    Assert.That(pool.transform.GetChild(47).gameObject.activeSelf, Is.True);
  }

  [Test]
  public void EnqueueDirectTransferBeam_AndUpdateAndIsSegmentBlocked_WorkEndToEnd()
  {
    var pool = CreateAwakenedPool();

    PowerSystemConfig.PowerTransferBeam_Enabled.Value = false;
    pool.EnqueueDirectTransferBeam(Vector3.zero, Vector3.up * 2f, true, Vector3.up, Vector3.down);
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.False);

    PowerSystemConfig.PowerTransferBeam_Enabled.Value = true;
    // Zero-distance guard
    pool.EnqueueDirectTransferBeam(Vector3.one, Vector3.one, true, Vector3.up, Vector3.down);
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.False);

    // Valid direct beam
    pool.EnqueueDirectTransferBeam(Vector3.zero, new Vector3(0f, 3f, 0f), false, Vector3.up, Vector3.down);
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.True);

    // IsSegmentBlocked guards
    Assert.That(InvokeIsSegmentBlocked(pool, Vector3.zero, new Vector3(0.01f, 0f, 0f)), Is.False);
    _fakeRaycastHits = 0;
    Assert.That(InvokeIsSegmentBlocked(pool, Vector3.zero, new Vector3(5f, 0f, 0f)), Is.False);
    _fakeRaycastHits = 1;
    Assert.That(InvokeIsSegmentBlocked(pool, Vector3.zero, new Vector3(5f, 0f, 0f)), Is.True);

    // Advance Update to trigger jitter refresh (and skip inactive slots)
    _harness.Registry.DeltaTime = 0.2f;
    InvokeLifecycle(pool, "Update");
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.True);

    // Advance past duration -> slot expires and deactivates
    _harness.Registry.DeltaTime = 10f;
    InvokeLifecycle(pool, "Update");
    Assert.That(pool.transform.GetChild(0).gameObject.activeSelf, Is.False);

    // Exhaust pool via EnqueueDirectTransferBeam
    for (var i = 0; i < 50; i++)
    {
      pool.EnqueueDirectTransferBeam(Vector3.zero, new Vector3(0f, 2f, 0f), true, Vector3.up, Vector3.down);
    }
    Assert.That(pool.transform.GetChild(47).gameObject.activeSelf, Is.True);
  }
}
