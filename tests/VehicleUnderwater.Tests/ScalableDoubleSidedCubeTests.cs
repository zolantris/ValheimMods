using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using Zolantris.ModUtils;
using Object = UnityEngine.Object;

namespace VehicleUnderwater.Tests;

[TestFixture]
[NonParallelizable]
public class ScalableDoubleSidedCubeTests
{
  private UnityTestHarness _unity = null!;
  private UnityMathAndHierarchyModule _math = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;

  private bool _prevForceDisableInit;
  private bool _prevEnabledFixedUpdateSync;
  private Material _prevTransparentDepthMaskMat = null!;
  private Material _prevWaterHeightMat = null!;

  private static FieldInfo? _cubeMaskMatField;
  private static FieldInfo? _visibleSurfaceMatField;
  private static FieldInfo? _zNetViewZdoField;

  private static bool _fakeIsPlaying;
  private static int _destroyCalls;
  private static int _destroyImmediateCalls;
  private static readonly List<PrimitiveType> CreatedPrimitiveTypes = new();
  private static readonly List<ZDO> CreatedZdos = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _math = new UnityMathAndHierarchyModule();
    _rendering = new UnityRenderingHarnessModule();
    _unity.UseModule(_math);
    _unity.UseModule(_rendering);

    _harmony = new Harmony($"com.vehicleunderwater.tests.cube.{Guid.NewGuid():N}");

    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    _prevEnabledFixedUpdateSync = ScalableDoubleSidedCube.EnabledFixedUpdateSync;
    _prevTransparentDepthMaskMat = LoadValheimVehicleAssets.TransparentDepthMaskMaterial;
    _prevWaterHeightMat = LoadValheimVehicleAssets.WaterHeightMaterial;

    _cubeMaskMatField ??= AccessTools.Field(typeof(ScalableDoubleSidedCube), "_CubeMaskMaterial");
    _visibleSurfaceMatField ??= AccessTools.Field(typeof(ScalableDoubleSidedCube), "_VisibleSurfaceMaterial");
    _zNetViewZdoField ??= AccessTools.Field(typeof(ZNetView), "m_zdo");

    ResetStaticState();
    InitAssetMaterials();
    ApplyHarmonyStubs();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in CreatedZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* best-effort */ }
    }
    CreatedZdos.Clear();

    ResetStaticState();

    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    ScalableDoubleSidedCube.EnabledFixedUpdateSync = _prevEnabledFixedUpdateSync;
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = _prevTransparentDepthMaskMat;
    LoadValheimVehicleAssets.WaterHeightMaterial = _prevWaterHeightMat;

    _rendering.Reset();
    _math.Reset();
    _unity.Dispose();
  }

  private static void ResetStaticState()
  {
    _cubeMaskMatField?.SetValue(null, null);
    _visibleSurfaceMatField?.SetValue(null, null);
    ZNetView.m_forceDisableInit = false;
    ScalableDoubleSidedCube.EnabledFixedUpdateSync = false;
    _fakeIsPlaying = false;
    _destroyCalls = 0;
    _destroyImmediateCalls = 0;
    CreatedPrimitiveTypes.Clear();
  }

  private void InitAssetMaterials()
  {
    var depthShader = Shader.Find("ValheimVehicles/TransparentDepthMask");
    var depthMat = new Material(depthShader)
    {
      renderQueue = 2899,
      color = new Color(0.1f, 0.2f, 0.3f, 0.4f)
    };
    LoadValheimVehicleAssets.TransparentDepthMaskMaterial = depthMat;

    var waterShader = Shader.Find("ValheimVehicles/WaterHeight");
    var waterMat = new Material(waterShader)
    {
      renderQueue = 3000,
      color = new Color(0.2f, 0.4f, 0.9f, 0.7f)
    };
    LoadValheimVehicleAssets.WaterHeightMaterial = waterMat;
  }

  private void ApplyHarmonyStubs()
  {
    var skip = new HarmonyMethod(typeof(ScalableDoubleSidedCubeTests), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDO), "SetSector"), skip);
    PatchPrefix(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), skip);
    PatchPrefix(AccessTools.Method(typeof(WaterMaskZoneColliderComponent), "Awake"), skip);

    PatchStrip(AccessTools.PropertyGetter(typeof(Application), nameof(Application.isPlaying)), nameof(Application_GetIsPlaying));
    PatchStrip(AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive)), nameof(GameObject_CreatePrimitive));

    // Track which destroy API SafeDestroy chooses while still letting NUnity execute destruction.
    PatchPrefix(AccessTools.Method(typeof(Object), nameof(Object.Destroy), new[] { typeof(Object) }),
      new HarmonyMethod(typeof(ScalableDoubleSidedCubeTests), nameof(Object_Destroy_Spy)) { priority = Priority.First });
    PatchPrefix(AccessTools.Method(typeof(Object), nameof(Object.DestroyImmediate), new[] { typeof(Object) }),
      new HarmonyMethod(typeof(ScalableDoubleSidedCubeTests), nameof(Object_DestroyImmediate_Spy)) { priority = Priority.First });
  }

  private void PatchPrefix(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null) _harmony.Patch(target, prefix: prefix);
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(ScalableDoubleSidedCubeTests), prefixName),
      transpiler: new HarmonyMethod(typeof(ScalableDoubleSidedCubeTests), nameof(StripOriginalBody)));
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
        if (mi.ReturnType == typeof(bool) || mi.ReturnType == typeof(int))
        {
          yield return new CodeInstruction(OpCodes.Ldc_I4_0);
        }
        else
        {
          var local = il.DeclareLocal(mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloca, local);
          yield return new CodeInstruction(OpCodes.Initobj, mi.ReturnType);
          yield return new CodeInstruction(OpCodes.Ldloc, local);
        }
      }
      else
      {
        yield return new CodeInstruction(OpCodes.Ldnull);
      }
    }
    yield return new CodeInstruction(OpCodes.Ret);
  }

  private static bool SkipMethod() => false;

  private static bool Application_GetIsPlaying(ref bool __result)
  {
    __result = _fakeIsPlaying;
    return false;
  }

  private static bool GameObject_CreatePrimitive(PrimitiveType type, ref GameObject __result)
  {
    CreatedPrimitiveTypes.Add(type);
    var go = new GameObject($"Primitive_{type}");
    go.AddComponent<MeshFilter>();
    go.AddComponent<MeshRenderer>();
    var box = (BoxCollider)RuntimeHelpers.GetUninitializedObject(typeof(BoxCollider));
    UnityTestHarness.Current!.Registry.RegisterComponent(go, box);
    __result = go;
    return false;
  }

  private static bool Object_Destroy_Spy()
  {
    _destroyCalls++;
    return true;
  }

  private static bool Object_DestroyImmediate_Spy()
  {
    _destroyImmediateCalls++;
    return true;
  }

  private ZDO CreateZdo(uint id)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, id);
    CreatedZdos.Add(zdo);
    return zdo;
  }

  private ZNetView AttachZNetView(GameObject go, ZDO? zdo)
  {
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nv);
    _zNetViewZdoField!.SetValue(nv, zdo);
    return nv;
  }

  private static ScalableDoubleSidedCube CreateCubeObject(string name = "CubeHost")
  {
    var go = new GameObject(name);
    return go.AddComponent<ScalableDoubleSidedCube>();
  }

  private static void InvokePrivateLifecycle(ScalableDoubleSidedCube cube, string methodName)
  {
    var method = AccessTools.Method(typeof(ScalableDoubleSidedCube), methodName);
    Assert.That(method, Is.Not.Null, $"Expected method {methodName} on ScalableDoubleSidedCube.");
    method!.Invoke(cube, null);
  }

  private static void AssertQuaternionApprox(Quaternion actual, Quaternion expected, float tolerance = 1e-4f)
  {
    // q and -q represent the same orientation.
    var dot = Mathf.Abs(Quaternion.Dot(actual, expected));
    Assert.That(dot, Is.GreaterThanOrEqualTo(1f - tolerance),
      $"Expected quaternion {expected}, got {actual} (|dot|={dot}).");
  }

  // ==================== Material Cache Tests ====================

  [Test]
  public void GetCubeMaskMaterial_CreatesCachesAndCopiesSourceProperties()
  {
    var first = ScalableDoubleSidedCube.GetCubeMaskMaterial();
    var second = ScalableDoubleSidedCube.GetCubeMaskMaterial();
    var viaProp = ScalableDoubleSidedCube.CubeMaskMaterial;

    Assert.That(first, Is.Not.Null);
    Assert.That(ReferenceEquals(first, second), Is.True);
    Assert.That(ReferenceEquals(first, viaProp), Is.True);
    Assert.That(ReferenceEquals(first, LoadValheimVehicleAssets.TransparentDepthMaskMaterial), Is.False);
    Assert.That(first.shader, Is.SameAs(LoadValheimVehicleAssets.TransparentDepthMaskMaterial.shader));
    Assert.That(first.renderQueue, Is.EqualTo(2899));
    Assert.That(first.color, Is.EqualTo(new Color(0.1f, 0.2f, 0.3f, 0.4f)));
  }

  [Test]
  public void GetCubeMaskMaterial_RecreatesMaterialWhenCachedInstanceIsDestroyed()
  {
    var first = ScalableDoubleSidedCube.GetCubeMaskMaterial();
    Object.DestroyImmediate(first);
    Assert.That(first == null, Is.True);

    var recreated = ScalableDoubleSidedCube.GetCubeMaskMaterial();
    Assert.That(recreated, Is.Not.Null);
    Assert.That(ReferenceEquals(recreated, first), Is.False);
    Assert.That(recreated.renderQueue, Is.EqualTo(2899));
  }

  [Test]
  public void GetVisibleSurfaceMaterial_CreatesCachesAndCopiesSourceProperties()
  {
    var first = ScalableDoubleSidedCube.GetVisibleSurfaceMaterial();
    var second = ScalableDoubleSidedCube.GetVisibleSurfaceMaterial();
    var viaProp = ScalableDoubleSidedCube.CubeVisibleSurfaceMaterial;

    Assert.That(first, Is.Not.Null);
    Assert.That(ReferenceEquals(first, second), Is.True);
    Assert.That(ReferenceEquals(first, viaProp), Is.True);
    Assert.That(ReferenceEquals(first, LoadValheimVehicleAssets.WaterHeightMaterial), Is.False);
    Assert.That(first.shader, Is.SameAs(LoadValheimVehicleAssets.WaterHeightMaterial.shader));
    Assert.That(first.renderQueue, Is.EqualTo(3000));
    Assert.That(first.color, Is.EqualTo(new Color(0.2f, 0.4f, 0.9f, 0.7f)));
  }

  [Test]
  public void GetVisibleSurfaceMaterial_RecreatesMaterialWhenCachedInstanceIsDestroyed()
  {
    var first = ScalableDoubleSidedCube.GetVisibleSurfaceMaterial();
    Object.DestroyImmediate(first);
    Assert.That(first == null, Is.True);

    var recreated = ScalableDoubleSidedCube.GetVisibleSurfaceMaterial();
    Assert.That(recreated, Is.Not.Null);
    Assert.That(ReferenceEquals(recreated, first), Is.False);
    Assert.That(recreated.renderQueue, Is.EqualTo(3000));
  }

  // ==================== InitCubes / CreateCube / CreateFaceMesh Tests ====================

  [Test]
  public void InitCubes_CreatesConfiguredMaskFaceChildAndColliderComponent()
  {
    var cube = CreateCubeObject();
    cube.baseFaceSize = 4f;
    cube.rectangleSize = new Vector3(3f, 2f, 5f);
    cube.CubeLayer = LayerHelpers.PieceNonSolidLayer;

    cube.InitCubes();

    Assert.That(CreatedPrimitiveTypes, Is.EqualTo(new[] { PrimitiveType.Cube }));
    Assert.That(cube.transform.localScale, Is.EqualTo(new Vector3(3f, 2f, 5f)));
    Assert.That(cube.transform.childCount, Is.EqualTo(1));

    var maskTransform = cube.transform.GetChild(0);
    var maskObj = maskTransform.gameObject;
    Assert.That(maskObj.name, Is.EqualTo("MaskFace"));
    Assert.That(maskObj.layer, Is.EqualTo(LayerHelpers.PieceNonSolidLayer));
    Assert.That(maskTransform.localPosition, Is.EqualTo(new Vector3(0f, 2f, 0f)));
    AssertQuaternionApprox(maskTransform.localRotation, Quaternion.Euler(90f, 0f, 0f));
    Assert.That(maskTransform.localScale, Is.EqualTo(new Vector3(1f, 1f, 0.1f)));

    var renderer = maskObj.GetComponent<MeshRenderer>();
    Assert.That(renderer, Is.Not.Null);
    Assert.That(renderer.sharedMaterial, Is.SameAs(ScalableDoubleSidedCube.CubeMaskMaterial));

    var collider = cube.GetCubeCollider();
    Assert.That(collider, Is.Not.Null);
    Assert.That(collider!.gameObject, Is.SameAs(maskObj));
    Assert.That(maskObj.GetComponent<WaterMaskZoneColliderComponent>(), Is.Not.Null);
  }

  [Test]
  public void InitCubes_IsIdempotentWhileMaskObjectIsAlive()
  {
    var cube = CreateCubeObject();

    cube.InitCubes();
    var firstMask = cube.transform.GetChild(0).gameObject;
    var firstCollider = cube.GetCubeCollider();

    cube.InitCubes();

    Assert.That(CreatedPrimitiveTypes.Count, Is.EqualTo(1));
    Assert.That(cube.transform.childCount, Is.EqualTo(1));
    Assert.That(cube.transform.GetChild(0).gameObject, Is.SameAs(firstMask));
    Assert.That(cube.GetCubeCollider(), Is.SameAs(firstCollider));
  }

  [Test]
  public void GetCubeCollider_ReturnsNullBeforeInit_AndCachesOrReacquiresAfterDestroy()
  {
    var cube = CreateCubeObject();
    Assert.That(cube.GetCubeCollider(), Is.Null);

    cube.InitCubes();
    var firstCollider = cube.GetCubeCollider();
    Assert.That(firstCollider, Is.Not.Null);
    Assert.That(cube.GetCubeCollider(), Is.SameAs(firstCollider));

    // Destroying the cached collider forces GetCubeCollider() to re-query _cubeMaskObj.
    Object.DestroyImmediate(firstCollider!);
    Assert.That(cube.GetCubeCollider(), Is.Null);
  }

  // ==================== Setup / Start / OnEnable Tests ====================

  [Test]
  public void Start_ReadsCustomMeshScaleFromZdoAndInitializesMaskCube()
  {
    var cube = CreateCubeObject();
    var zdo = CreateZdo(101u);
    zdo.Set(VehicleZdoVars.CustomMeshScale, new Vector3(6f, 3f, 9f));
    AttachZNetView(cube.gameObject, zdo);

    InvokePrivateLifecycle(cube, "Start");

    Assert.That(cube.rectangleSize, Is.EqualTo(new Vector3(6f, 3f, 9f)));
    Assert.That(cube.transform.localScale, Is.EqualTo(new Vector3(6f, 3f, 9f)));
    Assert.That(cube.transform.childCount, Is.EqualTo(1));
    Assert.That(cube.GetCubeCollider(), Is.Not.Null);
  }

  [Test]
  public void OnEnable_ReadsCustomMeshScaleAndDoesNotDuplicateOnSubsequentStart()
  {
    var cube = CreateCubeObject();
    var zdo = CreateZdo(102u);
    zdo.Set(VehicleZdoVars.CustomMeshScale, new Vector3(4f, 5f, 6f));
    AttachZNetView(cube.gameObject, zdo);

    InvokePrivateLifecycle(cube, "OnEnable");
    InvokePrivateLifecycle(cube, "Start");

    Assert.That(cube.rectangleSize, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(cube.transform.localScale, Is.EqualTo(new Vector3(4f, 5f, 6f)));
    Assert.That(CreatedPrimitiveTypes.Count, Is.EqualTo(1));
    Assert.That(cube.transform.childCount, Is.EqualTo(1));
  }

  [Test]
  public void Setup_PreservesExistingRectangleSizeWhenZdoScaleIsUnitOrMissing()
  {
    var cube = CreateCubeObject();
    cube.rectangleSize = new Vector3(2f, 3f, 4f);
    var zdo = CreateZdo(103u);
    AttachZNetView(cube.gameObject, zdo);

    InvokePrivateLifecycle(cube, "Start");

    Assert.That(cube.rectangleSize, Is.EqualTo(new Vector3(2f, 3f, 4f)));
    Assert.That(cube.transform.localScale, Is.EqualTo(new Vector3(2f, 3f, 4f)));
    Assert.That(cube.transform.childCount, Is.EqualTo(1));
  }

  [Test]
  public void Setup_AbortsWhenForceDisableInitIsTrue()
  {
    ZNetView.m_forceDisableInit = true;
    var cube = CreateCubeObject();
    var zdo = CreateZdo(104u);
    zdo.Set(VehicleZdoVars.CustomMeshScale, new Vector3(8f, 8f, 8f));
    AttachZNetView(cube.gameObject, zdo);

    InvokePrivateLifecycle(cube, "Start");

    Assert.That(cube.rectangleSize, Is.EqualTo(Vector3.one));
    Assert.That(cube.transform.localScale, Is.EqualTo(Vector3.one));
    Assert.That(CreatedPrimitiveTypes, Is.Empty);
    Assert.That(cube.GetCubeCollider(), Is.Null);
  }

  [Test]
  public void Setup_AbortsWhenZNetViewIsMissing()
  {
    var cube = CreateCubeObject();

    InvokePrivateLifecycle(cube, "OnEnable");

    Assert.That(CreatedPrimitiveTypes, Is.Empty);
    Assert.That(cube.GetCubeCollider(), Is.Null);
  }

  [Test]
  public void Setup_AbortsWhenZdoIsNull()
  {
    var cube = CreateCubeObject();
    AttachZNetView(cube.gameObject, null);

    InvokePrivateLifecycle(cube, "Start");

    Assert.That(CreatedPrimitiveTypes, Is.Empty);
    Assert.That(cube.GetCubeCollider(), Is.Null);
  }

  // ==================== Cleanup / SafeDestroy / OnDisable / OnDestroy Tests ====================

  [Test]
  public void Cleanup_InEditMode_UsesDestroyImmediateAndAllowsReinit()
  {
    _fakeIsPlaying = false;
    var cube = CreateCubeObject();
    cube.InitCubes();
    var maskObj = cube.transform.GetChild(0).gameObject;

    cube.Cleanup();

    Assert.That(_destroyImmediateCalls, Is.EqualTo(1));
    Assert.That(_destroyCalls, Is.EqualTo(0));
    Assert.That(maskObj == null, Is.True);

    cube.InitCubes();
    Assert.That(CreatedPrimitiveTypes.Count, Is.EqualTo(2));
  }

  [Test]
  public void Cleanup_InPlayMode_UsesDestroy()
  {
    _fakeIsPlaying = true;
    var cube = CreateCubeObject();
    cube.InitCubes();
    var maskObj = cube.transform.GetChild(0).gameObject;

    cube.Cleanup();

    Assert.That(_destroyCalls, Is.EqualTo(1));
    Assert.That(_destroyImmediateCalls, Is.EqualTo(0));
    Assert.That(maskObj == null, Is.True);
  }

  [Test]
  public void Cleanup_WhenNoMaskExists_DoesNotThrowOrDestroy()
  {
    var cube = CreateCubeObject();

    Assert.DoesNotThrow(() => cube.Cleanup());
    Assert.That(_destroyCalls, Is.EqualTo(0));
    Assert.That(_destroyImmediateCalls, Is.EqualTo(0));
  }

  [Test]
  public void OnDisable_CallsCleanupAndDestroysMaskObject()
  {
    _fakeIsPlaying = true;
    var cube = CreateCubeObject();
    cube.InitCubes();
    var maskObj = cube.transform.GetChild(0).gameObject;

    InvokePrivateLifecycle(cube, "OnDisable");

    Assert.That(_destroyCalls, Is.EqualTo(1));
    Assert.That(maskObj == null, Is.True);
  }

  [Test]
  public void OnDestroy_CallsCleanupAndDestroysMaskObject()
  {
    _fakeIsPlaying = false;
    var cube = CreateCubeObject();
    cube.InitCubes();
    var maskObj = cube.transform.GetChild(0).gameObject;

    InvokePrivateLifecycle(cube, "OnDestroy");

    Assert.That(_destroyImmediateCalls, Is.EqualTo(1));
    Assert.That(maskObj == null, Is.True);
  }

  // ==================== UpdateScale Tests ====================

  [Test]
  public void UpdateScale_UpdatesRectangleSizeAndTransformLocalScale()
  {
    var cube = CreateCubeObject();
    var firstScale = new Vector3(7f, 2f, 11f);
    var secondScale = new Vector3(1.5f, 4.5f, 3.25f);

    cube.UpdateScale(firstScale);
    Assert.That(cube.rectangleSize, Is.EqualTo(firstScale));
    Assert.That(cube.transform.localScale, Is.EqualTo(firstScale));

    cube.UpdateScale(secondScale);
    Assert.That(cube.rectangleSize, Is.EqualTo(secondScale));
    Assert.That(cube.transform.localScale, Is.EqualTo(secondScale));
  }
}
