using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;

namespace VehicleLand.Tests;

[TestFixture]
[NonParallelizable]
public class MovingTreadComponentTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.vehicleland.moving_tread";
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private UnityRenderingHarnessModule _rendering = null!;
  private Harmony _harmony = null!;

  // Saved global/static state
  private GameObject? _origFallbackTreadPrefab;
  private GameObject? _origFallbackWheelPrefab;
  private float _origTreadRadiusScalar;
  private int _origTerrainLayer;
  private int _origPieceLayer;
  private LayerMask _origRamColliderExcludeLayers;

  // Per-test backing stores for Unity APIs not yet modeled in NUnity
  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class HingeState
  {
    public Vector3 Anchor;
    public JointMotor Motor;
  }

  private sealed class BodyExtras
  {
    public float Mass;
    public float LinearDamping;
    public float AngularDamping;
  }

  private sealed class ColliderState
  {
    public LayerMask IncludeLayers;
    public LayerMask ExcludeLayers;
    public bool IsTrigger = true;
  }

  private sealed class HullGenerateCall
  {
    public GameObject TargetParent = null!;
    public Vector3 Offset;
    public float DistanceThreshold;
    public List<GameObject> ChildGameObjects = new();
  }

  private static UnityTestHarness? _activeUnity;
  private static readonly Dictionary<string, int> LayerMap = new(StringComparer.Ordinal)
  {
    ["Default"] = 0,
    ["TransparentFX"] = 1,
    ["Ignore Raycast"] = 2,
    ["Water"] = 4,
    ["UI"] = 5,
    ["character"] = 9,
    ["piece"] = 10,
    ["terrain"] = 11,
    ["static_solid"] = 12,
    ["item"] = 13,
    ["Default_small"] = 14,
    ["character_net"] = 15,
    ["vehicle"] = 29
  };

  private static readonly Dictionary<Collision, GameObject> CollisionGameObjects = new(RefEq<Collision>.Instance);
  private static readonly Dictionary<Joint, HingeState> HingeStates = new(RefEq<Joint>.Instance);
  private static readonly Dictionary<Rigidbody, BodyExtras> BodyExtraStates = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<Collider, ColliderState> ColliderStates = new(RefEq<Collider>.Instance);
  private static readonly List<string> LoggedErrors = new();
  private static readonly List<HullGenerateCall> HullGenerateCalls = new();
  private static readonly Dictionary<ConvexHullAPI, int> HullDestroyCalls = new(RefEq<ConvexHullAPI>.Instance);
  private static readonly Dictionary<ConvexHullAPI, int> HullUpdateBoundsCalls = new(RefEq<ConvexHullAPI>.Instance);
  private static Func<ConvexHullAPI, List<MeshCollider?>>? _hullMeshColliderFactory;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _rendering = new UnityRenderingHarnessModule();
    _unity.UseModule(_rendering);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _unity.Registry.FixedTimeSeconds = 0f;
    _activeUnity = _unity;

    _origFallbackTreadPrefab = MovingTreadComponent.fallbackTreadPrefab;
    _origFallbackWheelPrefab = MovingTreadComponent.fallbackWheelPrefab;
    _origTreadRadiusScalar = VehicleLandMovementController.treadRadiusScalar;
    _origTerrainLayer = LayerHelpers.TerrainLayer;
    _origPieceLayer = LayerHelpers.PieceLayer;
    _origRamColliderExcludeLayers = LayerHelpers.RamColliderExcludeLayers;

    MovingTreadComponent.fallbackTreadPrefab = null!;
    MovingTreadComponent.fallbackWheelPrefab = null!;
    VehicleLandMovementController.treadRadiusScalar = 1f;
    LayerHelpers.TerrainLayer = LayerMap["terrain"];
    LayerHelpers.PieceLayer = LayerMap["piece"];
    LayerHelpers.RamColliderExcludeLayers = 1 << 20;

    ResetHookState();

    _harmony = new Harmony(HarmonyId);
    PatchBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      _harmony?.UnpatchAll(HarmonyId);
    }
    finally
    {
      ResetHookState();
      _activeUnity = null;

      MovingTreadComponent.fallbackTreadPrefab = _origFallbackTreadPrefab!;
      MovingTreadComponent.fallbackWheelPrefab = _origFallbackWheelPrefab!;
      VehicleLandMovementController.treadRadiusScalar = _origTreadRadiusScalar;
      LayerHelpers.TerrainLayer = _origTerrainLayer;
      LayerHelpers.PieceLayer = _origPieceLayer;
      LayerHelpers.RamColliderExcludeLayers = _origRamColliderExcludeLayers;

      _unity.Dispose();
    }
  }

  private static void ResetHookState()
  {
    CollisionGameObjects.Clear();
    HingeStates.Clear();
    BodyExtraStates.Clear();
    ColliderStates.Clear();
    LoggedErrors.Clear();
    HullGenerateCalls.Clear();
    HullDestroyCalls.Clear();
    HullUpdateBoundsCalls.Clear();
    _hullMeshColliderFactory = null;
  }

  private void PatchBoundaries()
  {
    // LayerMask.GetMask
    PatchStrip(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      nameof(LayerMask_GetMask_Prefix));

    // Debug.LogError
    PatchStrip(
      AccessTools.Method(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) }),
      nameof(Debug_LogError_Prefix));

    // Object.Instantiate(original, parent)
    PatchStrip(
      AccessTools.Method(
        typeof(UnityEngine.Object),
        "Internal_CloneSingleWithParent",
        new[] { typeof(UnityEngine.Object), typeof(Transform), typeof(bool) }),
      nameof(Object_CloneSingleWithParent_Prefix));

    // Collision.gameObject
    PatchStrip(
      AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.gameObject)),
      nameof(Collision_GetGameObject_Prefix));

    // HingeJoint / Joint anchor & motor
    PatchStrip(AccessTools.PropertyGetter(typeof(Joint), nameof(Joint.anchor)), nameof(Hinge_GetAnchor_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Joint), nameof(Joint.anchor)), nameof(Hinge_SetAnchor_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(HingeJoint), nameof(HingeJoint.motor)), nameof(Hinge_GetMotor_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(HingeJoint), nameof(HingeJoint.motor)), nameof(Hinge_SetMotor_Prefix));

    // Rigidbody mass & damping (isKinematic/useGravity/Move are handled by RigidbodyHarnessModule)
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Body_GetMass_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.mass)), nameof(Body_SetMass_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(Body_GetLinearDamping_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.linearDamping)), nameof(Body_SetLinearDamping_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(Body_GetAngularDamping_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.angularDamping)), nameof(Body_SetAngularDamping_Prefix));

    // Collider layer masks & isTrigger
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_GetIncludeLayers_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.includeLayers)), nameof(Collider_SetIncludeLayers_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_GetExcludeLayers_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.excludeLayers)), nameof(Collider_SetExcludeLayers_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_GetIsTrigger_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Collider), nameof(Collider.isTrigger)), nameof(Collider_SetIsTrigger_Prefix));

    // ConvexHullAPI native-mesh generation boundaries (AddLocalPhysicMaterial runs real production code)
    PatchPrefix(
      AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.DestroyAllConvexMeshes)),
      nameof(Hull_DestroyAllConvexMeshes_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.GenerateMeshesFromChildColliders)),
      nameof(Hull_GenerateMeshesFromChildColliders_Prefix));
    PatchPrefix(
      AccessTools.Method(typeof(ConvexHullAPI), nameof(ConvexHullAPI.UpdateConvexHullBounds)),
      nameof(Hull_UpdateConvexHullBounds_Prefix));

    // Prevent VehicleLandMovementController.Awake from running during bare parent setup
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnEnable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehicleLandMovementController), "OnDisable"), nameof(SkipMethod));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(MovingTreadComponentTests), prefixName));
  }

  private void PatchStrip(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(
      target,
      prefix: new HarmonyMethod(typeof(MovingTreadComponentTests), prefixName),
      transpiler: new HarmonyMethod(typeof(MovingTreadComponentTests), nameof(StripOriginalBody)));
  }

  private static IEnumerable<CodeInstruction> StripOriginalBody(
    IEnumerable<CodeInstruction> _,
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

  private static bool SkipMethod() => false;

  private static bool LayerMask_GetMask_Prefix(string[] layerNames, ref int __result)
  {
    var mask = 0;
    if (layerNames != null)
    {
      foreach (var name in layerNames)
      {
        if (name != null && LayerMap.TryGetValue(name, out var id))
        {
          mask |= 1 << id;
        }
      }
    }
    __result = mask;
    return false;
  }

  private static bool Debug_LogError_Prefix(object message)
  {
    LoggedErrors.Add(message?.ToString() ?? string.Empty);
    return false;
  }

  private static bool Object_CloneSingleWithParent_Prefix(
    UnityEngine.Object data,
    Transform parent,
    bool worldPositionStays,
    ref UnityEngine.Object __result)
  {
    var sourceGo = data as GameObject;
    var name = sourceGo != null ? sourceGo.name : "Clone";
    var clone = new GameObject($"{name}(Clone)");
    if (parent != null)
    {
      clone.transform.SetParent(parent, worldPositionStays);
    }
    __result = clone;
    return false;
  }

  private static bool Collision_GetGameObject_Prefix(Collision __instance, ref GameObject? __result)
  {
    __result = CollisionGameObjects.TryGetValue(__instance, out var go) ? go : null;
    return false;
  }

  private static HingeState GetHingeState(Joint joint)
  {
    if (!HingeStates.TryGetValue(joint, out var state))
    {
      state = new HingeState();
      HingeStates[joint] = state;
    }
    return state;
  }

  private static bool Hinge_GetAnchor_Prefix(Joint __instance, ref Vector3 __result)
  {
    __result = GetHingeState(__instance).Anchor;
    return false;
  }

  private static bool Hinge_SetAnchor_Prefix(Joint __instance, Vector3 value)
  {
    GetHingeState(__instance).Anchor = value;
    return false;
  }

  private static bool Hinge_GetMotor_Prefix(HingeJoint __instance, ref JointMotor __result)
  {
    __result = GetHingeState(__instance).Motor;
    return false;
  }

  private static bool Hinge_SetMotor_Prefix(HingeJoint __instance, JointMotor value)
  {
    GetHingeState(__instance).Motor = value;
    return false;
  }

  private static BodyExtras GetBodyExtras(Rigidbody rb)
  {
    if (!BodyExtraStates.TryGetValue(rb, out var extras))
    {
      extras = new BodyExtras();
      BodyExtraStates[rb] = extras;
    }
    return extras;
  }

  private static bool Body_GetMass_Prefix(Rigidbody __instance, ref float __result)
  {
    __result = GetBodyExtras(__instance).Mass;
    return false;
  }

  private static bool Body_SetMass_Prefix(Rigidbody __instance, float value)
  {
    GetBodyExtras(__instance).Mass = value;
    return false;
  }

  private static bool Body_GetLinearDamping_Prefix(Rigidbody __instance, ref float __result)
  {
    __result = GetBodyExtras(__instance).LinearDamping;
    return false;
  }

  private static bool Body_SetLinearDamping_Prefix(Rigidbody __instance, float value)
  {
    GetBodyExtras(__instance).LinearDamping = value;
    return false;
  }

  private static bool Body_GetAngularDamping_Prefix(Rigidbody __instance, ref float __result)
  {
    __result = GetBodyExtras(__instance).AngularDamping;
    return false;
  }

  private static bool Body_SetAngularDamping_Prefix(Rigidbody __instance, float value)
  {
    GetBodyExtras(__instance).AngularDamping = value;
    return false;
  }

  private static ColliderState GetColliderState(Collider col)
  {
    if (!ColliderStates.TryGetValue(col, out var state))
    {
      state = new ColliderState();
      ColliderStates[col] = state;
    }
    return state;
  }

  private static bool Collider_GetIncludeLayers_Prefix(Collider __instance, ref LayerMask __result)
  {
    __result = GetColliderState(__instance).IncludeLayers;
    return false;
  }

  private static bool Collider_SetIncludeLayers_Prefix(Collider __instance, LayerMask value)
  {
    GetColliderState(__instance).IncludeLayers = value;
    return false;
  }

  private static bool Collider_GetExcludeLayers_Prefix(Collider __instance, ref LayerMask __result)
  {
    __result = GetColliderState(__instance).ExcludeLayers;
    return false;
  }

  private static bool Collider_SetExcludeLayers_Prefix(Collider __instance, LayerMask value)
  {
    GetColliderState(__instance).ExcludeLayers = value;
    return false;
  }

  private static bool Collider_GetIsTrigger_Prefix(Collider __instance, ref bool __result)
  {
    __result = GetColliderState(__instance).IsTrigger;
    return false;
  }

  private static bool Collider_SetIsTrigger_Prefix(Collider __instance, bool value)
  {
    GetColliderState(__instance).IsTrigger = value;
    return false;
  }

  private static bool Hull_DestroyAllConvexMeshes_Prefix(ConvexHullAPI __instance)
  {
    HullDestroyCalls[__instance] = HullDestroyCalls.TryGetValue(__instance, out var c) ? c + 1 : 1;
    __instance.convexHullMeshColliders.Clear();
    return false;
  }

  private static bool Hull_GenerateMeshesFromChildColliders_Prefix(
    ConvexHullAPI __instance,
    GameObject targetParentGameObject,
    Vector3 offset,
    float distanceThreshold,
    List<GameObject> childGameObjects)
  {
    HullGenerateCalls.Add(new HullGenerateCall
    {
      TargetParent = targetParentGameObject,
      Offset = offset,
      DistanceThreshold = distanceThreshold,
      ChildGameObjects = new List<GameObject>(childGameObjects)
    });

    if (_hullMeshColliderFactory != null)
    {
      foreach (var mc in _hullMeshColliderFactory(__instance))
      {
        __instance.convexHullMeshColliders.Add(mc!);
      }
    }
    return false;
  }

  private static bool Hull_UpdateConvexHullBounds_Prefix(ConvexHullAPI __instance)
  {
    HullUpdateBoundsCalls[__instance] = HullUpdateBoundsCalls.TryGetValue(__instance, out var c) ? c + 1 : 1;
    return false;
  }

  private static Collision MakeCollision(GameObject other)
  {
    var collision = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    CollisionGameObjects[collision] = other;
    return collision;
  }

  private static void InvokeLifecycle(object target, string methodName, params object?[] args)
  {
    var method = target.GetType().GetMethod(methodName, AnyInstance);
    Assert.That(method, Is.Not.Null, $"Method '{methodName}' not found on {target.GetType().Name}.");
    method!.Invoke(target, args);
  }

  private static T GetPrivateField<T>(object target, string fieldName)
  {
    var field = target.GetType().GetField(fieldName, AnyInstance);
    Assert.That(field, Is.Not.Null, $"Field '{fieldName}' not found on {target.GetType().Name}.");
    return (T)field!.GetValue(target)!;
  }

  private static void SetPrivateField(object target, string fieldName, object? value)
  {
    var field = target.GetType().GetField(fieldName, AnyInstance);
    Assert.That(field, Is.Not.Null, $"Field '{fieldName}' not found on {target.GetType().Name}.");
    field!.SetValue(target, value);
  }

  private static GameObject CreateChild(Transform parent, string name)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    return go;
  }

  private static (GameObject Root, VehicleLandMovementController Controller, MovingTreadComponent Tread) CreateTreadRig(string treadName = "treads_left")
  {
    var root = new GameObject("VehicleRoot");
    var controller = root.AddComponent<VehicleLandMovementController>();
    var treadGo = CreateChild(root.transform, treadName);
    var tread = treadGo.AddComponent<MovingTreadComponent>();
    tread.vehicleLandMovementController = controller;
    tread.treadParent = treadGo.transform;
    tread.treadPrefab = new GameObject("TreadPrefab");
    tread.OnEnable();
    return (root, controller, tread);
  }

  // =========================================================================
  // Lifecycle: Awake, Start, OnEnable, OnDisable, OnDestroy
  // =========================================================================

  [Test]
  public void Awake_DiscoversRotatorsFallbackPrefabAndTreadsChild()
  {
    var root = new GameObject("treads_left");
    var rotators = CreateChild(root.transform, "rotators");
    var wheelA = CreateChild(rotators.transform, "wheel_a");
    var wheelB = CreateChild(rotators.transform, "wheel_b");
    var hingeA = wheelA.AddComponent<HingeJoint>();
    var hingeB = wheelB.AddComponent<HingeJoint>();
    var treadsChild = CreateChild(root.transform, "treads");

    var fallbackPrefab = new GameObject("FallbackTread");
    MovingTreadComponent.fallbackTreadPrefab = fallbackPrefab;

    var comp = root.AddComponent<MovingTreadComponent>();
    comp.Awake();

    Assert.Multiple(() =>
    {
      Assert.That(comp.rotatorParent, Is.SameAs(rotators.transform));
      Assert.That(comp.treadPrefab, Is.SameAs(fallbackPrefab));
      Assert.That(comp.treadParent, Is.SameAs(treadsChild.transform));
      Assert.That(comp._wheelRotators, Is.EqualTo(new[] { hingeA, hingeB }));
    });
  }

  [Test]
  public void Awake_PreservesExplicitReferencesAndFallsBackTreadParentToSelf()
  {
    var root = new GameObject("treads_right");
    var explicitPrefab = new GameObject("ExplicitTread");
    var fallbackPrefab = new GameObject("FallbackTread");
    MovingTreadComponent.fallbackTreadPrefab = fallbackPrefab;

    var explicitParent = new GameObject("ExplicitParent").transform;
    var existingHinge = new GameObject("ExistingWheel").AddComponent<HingeJoint>();
    var rotators = CreateChild(root.transform, "rotators");
    CreateChild(rotators.transform, "ignored_wheel").AddComponent<HingeJoint>();

    var comp = root.AddComponent<MovingTreadComponent>();
    comp.treadPrefab = explicitPrefab;
    comp.treadParent = explicitParent;
    comp._wheelRotators.Add(existingHinge);

    comp.Awake();

    Assert.Multiple(() =>
    {
      Assert.That(comp.treadPrefab, Is.SameAs(explicitPrefab));
      Assert.That(comp.treadParent, Is.SameAs(explicitParent));
      Assert.That(comp._wheelRotators, Is.EqualTo(new[] { existingHinge }));
    });

    // When neither explicit treadParent nor child "treads" exists, falls back to own transform
    var bare = new GameObject("bare_treads");
    var bareComp = bare.AddComponent<MovingTreadComponent>();
    bareComp.Awake();

    Assert.Multiple(() =>
    {
      Assert.That(bareComp.rotatorParent == null, Is.True);
      Assert.That(bareComp.treadParent, Is.SameAs(bare.transform));
      Assert.That(bareComp._wheelRotators, Is.Empty);
    });
  }

  [Test]
  public void Start_FindsParentControllerAndInitializesConvexHullComponent()
  {
    var root = new GameObject("VehicleRoot");
    var controller = root.AddComponent<VehicleLandMovementController>();
    var treadGo = CreateChild(root.transform, "treads_left");
    var tread = treadGo.AddComponent<MovingTreadComponent>();
    tread.treadParent = treadGo.transform;

    tread.Start();

    Assert.Multiple(() =>
    {
      Assert.That(tread.vehicleLandMovementController, Is.SameAs(controller));
      Assert.That(tread.convexHullComponent != null, Is.True);
      Assert.That(tread.convexHullComponent!.m_colliderParentTransform, Is.SameAs(treadGo.transform));
      Assert.That(tread.convexHullComponent.parentTransform, Is.SameAs(treadGo.transform));
      Assert.That(tread.convexHullComponent.HasPreviewGeneration, Is.False);
      Assert.That(tread.convexHullComponent.ShouldDestroyOnGenerate, Is.True);
      Assert.That(tread.convexHullComponent.IsAllowedAsHullOverride("Tread_0"), Is.True);
      Assert.That(tread.convexHullComponent.IsAllowedAsHullOverride("wheel_0"), Is.False);
    });
  }

  [Test]
  public void OnDisable_And_OnDestroy_CleanUpTreadsConvexMeshesRuntimeStateAndCenterObj()
  {
    var (_, _, tread) = CreateTreadRig();
    tread.InitConvexHullComponent();
    var hull = tread.convexHullComponent!;

    var treadObjA = new GameObject("tread_a");
    var treadObjB = new GameObject("tread_b");
    UnityEngine.Object.Destroy(treadObjB);
    tread.InitSingleTread(treadObjA);
    GetPrivateField<List<GameObject>>(tread, "_generatedTreadObjects").Add(treadObjB);
    tread._wheelRotators.Add(new GameObject("wheel").AddComponent<HingeJoint>());
    tread.CreateCenteringObject();
    var center = tread.CenterObj;

    tread.OnDisable();

    Assert.Multiple(() =>
    {
      Assert.That(treadObjA == null, Is.True);
      Assert.That(HullDestroyCalls[hull], Is.EqualTo(1));
      Assert.That(tread._wheelRotators, Is.Empty);
      Assert.That(tread._movingTreads, Is.Empty);
      Assert.That(tread._treadTargetPointMap, Is.Empty);
      Assert.That(tread._treadTargetPoints, Is.Empty);
      Assert.That(tread._treadProgress, Is.Empty);
      Assert.That(tread.originalTreadPositions, Is.Empty);
      Assert.That(tread.localBounds, Is.EqualTo(new Bounds(Vector3.zero, Vector3.one)));
      Assert.That(GetPrivateField<bool>(tread, "_hasInitLocalBounds"), Is.True);
      Assert.That(center != null, Is.True, "OnDisable must not destroy CenterObj.");
    });

    tread.OnDestroy();

    Assert.Multiple(() =>
    {
      Assert.That(HullDestroyCalls[hull], Is.EqualTo(2));
      Assert.That(center == null, Is.True, "OnDestroy must destroy CenterObj.");
    });

    // Safe when CenterObj and convexHullComponent are absent
    var bare = new GameObject("bare").AddComponent<MovingTreadComponent>();
    Assert.DoesNotThrow(() => bare.OnDestroy());
  }

  // =========================================================================
  // Collision / Ground Detection & Global Bounds & Name Filter
  // =========================================================================

  [Test]
  public void OnCollisionStay_And_IsOnGround_TrackExternalTerrainTouchesAndExpiration()
  {
    var (root, _, tread) = CreateTreadRig();
    var sameRootChild = CreateChild(root.transform, "hull_collider");
    sameRootChild.layer = LayerHelpers.TerrainLayer;

    var otherNonTerrain = new GameObject("rock");
    otherNonTerrain.layer = LayerMap["Default"];

    var terrain = new GameObject("terrain_mesh");
    terrain.layer = LayerHelpers.TerrainLayer;

    _unity.Registry.FixedTimeSeconds = 5f;
    Assert.That(tread.IsOnGround(), Is.False);

    // Same root must be ignored even if on terrain layer
    InvokeLifecycle(tread, "OnCollisionStay", MakeCollision(sameRootChild));
    Assert.That(tread.IsOnGround(), Is.False);

    // Non-terrain layer must be ignored
    InvokeLifecycle(tread, "OnCollisionStay", MakeCollision(otherNonTerrain));
    Assert.That(tread.IsOnGround(), Is.False);

    // External terrain sets last touch time
    InvokeLifecycle(tread, "OnCollisionStay", MakeCollision(terrain));
    Assert.That(tread.IsOnGround(), Is.True);

    // Still grounded just before expiration
    _unity.Registry.FixedTimeSeconds = 14.99f;
    Assert.That(tread.IsOnGround(), Is.True);

    // Expired strictly at +10s
    _unity.Registry.FixedTimeSeconds = 15f;
    Assert.That(tread.IsOnGround(), Is.False);
  }

  [Test]
  public void GetGlobalBounds_UsesTransformPositionWithoutCenterObjAndCenterObjPositionWhenPresent()
  {
    var (_, _, tread) = CreateTreadRig();
    tread.transform.position = new Vector3(10f, 2f, -4f);
    tread.localBounds = new Bounds(Vector3.zero, new Vector3(2f, 3f, 6f));

    var withoutCenter = tread.GetGlobalBounds();
    Assert.Multiple(() =>
    {
      Assert.That(withoutCenter.center, Is.EqualTo(new Vector3(10f, 2f, -4f)));
      Assert.That(withoutCenter.size, Is.EqualTo(new Vector3(2f, 3f, 6f)));
    });

    tread.CreateCenteringObject();
    tread.CenterObj.transform.position = new Vector3(12f, 5f, 1f);

    var withCenter = tread.GetGlobalBounds();
    Assert.Multiple(() =>
    {
      Assert.That(withCenter.center, Is.EqualTo(new Vector3(12f, 5f, 1f)));
      Assert.That(withCenter.size, Is.EqualTo(new Vector3(2f, 3f, 6f)));
    });
  }

  [TestCase("tread_0_top", true)]
  [TestCase("TREAD_FRONT", true)]
  [TestCase("left_tread_mesh", true)]
  [TestCase("wheel_0", false)]
  [TestCase("", false)]
  public void AllowTreadsObject_MatchesCaseInsensitiveTreadSubstring(string name, bool expected)
  {
    var (_, _, tread) = CreateTreadRig();
    Assert.That(tread.AllowTreadsObject(name), Is.EqualTo(expected));
  }

  // =========================================================================
  // ConvexHull Initialization & Centering Object
  // =========================================================================

  [Test]
  public void InitConvexHullComponent_GuardsNullControllerAndPrioritizesMaterialOverride()
  {
    var orphan = new GameObject("orphan").AddComponent<MovingTreadComponent>();
    orphan.InitConvexHullComponent();
    Assert.That(orphan.convexHullComponent == null, Is.True);

    // Falls back to controller.treadPhysicMaterial
    var (_, controller, tread) = CreateTreadRig();
    var controllerMat = (PhysicsMaterial)RuntimeHelpers.GetUninitializedObject(typeof(PhysicsMaterial));
    var overrideMat = (PhysicsMaterial)RuntimeHelpers.GetUninitializedObject(typeof(PhysicsMaterial));

    tread.InitConvexHullComponent();
    Assert.Multiple(() =>
    {
      Assert.That(tread.convexHullComponent != null, Is.True);
      Assert.That(tread.convexHullComponent!.HasPhysicMaterial, Is.False);
      Assert.That(tread.convexHullComponent.localPhysicMaterial == null, Is.True);
    });

    controller.treadPhysicMaterial = controllerMat;
    tread.InitConvexHullComponent();
    Assert.Multiple(() =>
    {
      Assert.That(tread.convexHullComponent!.HasPhysicMaterial, Is.True);
      Assert.That(tread.convexHullComponent.localPhysicMaterial, Is.SameAs(controllerMat));
    });

    // Explicit override takes precedence and reuses existing ConvexHullAPI component
    var existingHull = tread.convexHullComponent;
    tread.treadPhysicMaterialOverride = overrideMat;
    tread.InitConvexHullComponent();
    Assert.Multiple(() =>
    {
      Assert.That(tread.convexHullComponent, Is.SameAs(existingHull));
      Assert.That(tread.convexHullComponent!.localPhysicMaterial, Is.SameAs(overrideMat));
      Assert.That(tread.gameObject.GetComponents<ConvexHullAPI>().Length, Is.EqualTo(1));
    });
  }

  [Test]
  public void CreateCenteringObject_CreatesNamedIgnoreRaycastChildAndResetsExistingTransform()
  {
    var (_, _, tread) = CreateTreadRig();
    tread.CreateCenteringObject();
    var first = tread.CenterObj;

    Assert.Multiple(() =>
    {
      Assert.That(first != null, Is.True);
      Assert.That(first!.name, Is.EqualTo("Treads_CenterObj"));
      Assert.That(first.layer, Is.EqualTo(LayerMap["Ignore Raycast"]));
      Assert.That(first.transform.parent, Is.SameAs(tread.transform));
      Assert.That(first.transform.localRotation, Is.EqualTo(Quaternion.identity));
      Assert.That(first.transform.localScale, Is.EqualTo(Vector3.one));
    });

    first.transform.localRotation = Quaternion.Euler(30f, 45f, 60f);
    first.transform.localScale = Vector3.one * 3f;

    tread.CreateCenteringObject();

    Assert.Multiple(() =>
    {
      Assert.That(tread.CenterObj, Is.SameAs(first));
      Assert.That(tread.CenterObj.transform.localRotation, Is.EqualTo(Quaternion.identity));
      Assert.That(tread.CenterObj.transform.localScale, Is.EqualTo(Vector3.one));
    });
  }

  // =========================================================================
  // Rotators & Rigidbodies & Speed / Direction
  // =========================================================================

  [Test]
  public void UpdateRotators_SyncsTransformsSetsAnchorToParentAndUpdatesMotor()
  {
    var (_, _, tread) = CreateTreadRig();
    var parent = new GameObject("RotatorParent");
    parent.transform.position = new Vector3(1f, 2f, 3f);

    var wheel = CreateChild(parent.transform, "wheel");
    wheel.transform.position = new Vector3(1f, 2f, 5f);
    var hinge = wheel.AddComponent<HingeJoint>();
    tread._wheelRotators.Add(hinge);

    tread.SetSpeed(2f);
    tread.speedMultiplierOverride = 1.5f;

    tread.UpdateRotators();

    Assert.Multiple(() =>
    {
      Assert.That(_physics.SyncTransformsCalls, Is.GreaterThanOrEqualTo(1));
      Assert.That(hinge.anchor, Is.EqualTo(new Vector3(0f, 0f, -2f)));
      Assert.That(hinge.motor.force, Is.EqualTo(150f).Within(1e-4f));
      Assert.That(hinge.motor.targetVelocity, Is.EqualTo(150f).Within(1e-4f));
    });
  }

  [Test]
  public void AddRigidbodyToChild_AddsOrReusesRigidbodyWithExpectedKinematicSettings()
  {
    var child = new GameObject("tread_link");
    var added = MovingTreadComponent.AddRigidbodyToChild(child.transform);

    Assert.Multiple(() =>
    {
      Assert.That(added != null, Is.True);
      Assert.That(added!.mass, Is.EqualTo(20f));
      Assert.That(added.linearDamping, Is.EqualTo(0f));
      Assert.That(added.angularDamping, Is.EqualTo(0f));
      Assert.That(added.useGravity, Is.False);
      Assert.That(added.isKinematic, Is.True);
    });

    added.mass = 99f;
    added.linearDamping = 5f;
    added.angularDamping = 4f;
    added.useGravity = true;
    added.isKinematic = false;

    var reused = MovingTreadComponent.AddRigidbodyToChild(child.transform);

    Assert.Multiple(() =>
    {
      Assert.That(reused, Is.SameAs(added));
      Assert.That(child.GetComponents<Rigidbody>().Length, Is.EqualTo(1));
      Assert.That(reused.mass, Is.EqualTo(20f));
      Assert.That(reused.linearDamping, Is.EqualTo(0f));
      Assert.That(reused.angularDamping, Is.EqualTo(0f));
      Assert.That(reused.useGravity, Is.False);
      Assert.That(reused.isKinematic, Is.True);
    });
  }

  [TestCase(0f, 0f)]
  [TestCase(0.005f, 0f)]
  [TestCase(0.05f, 0.01f)]
  [TestCase(0.1f, 0.1f)]
  [TestCase(2.5f, 2.5f)]
  public void SetSpeed_HandlesNonNegativeThresholdsAsContracted(float input, float expected)
  {
    var (_, _, tread) = CreateTreadRig();
    tread.SetSpeed(input);
    Assert.That(GetPrivateField<float>(tread, "speedMultiplier"), Is.EqualTo(expected).Within(1e-5f));
  }

  [Test]
  public void SetDirection_UpdatesIsForwardFlag()
  {
    var (_, _, tread) = CreateTreadRig();
    Assert.That(tread.isForward, Is.True);
    tread.SetDirection(false);
    Assert.That(tread.isForward, Is.False);
    tread.SetDirection(true);
    Assert.That(tread.isForward, Is.True);
  }

  // =========================================================================
  // Single Tread Init, LocalTransform & Full Tread Generation
  // =========================================================================

  [Test]
  public void InitSingleTread_ScalesEncapsulatesBoundsRegistersMapsAndHandlesMissingController()
  {
    var (_, _, tread) = CreateTreadRig();
    VehicleLandMovementController.treadRadiusScalar = 2f;

    var linkA = new GameObject("tread_a");
    linkA.transform.localPosition = new Vector3(0f, 1f, 2f);
    linkA.transform.localRotation = Quaternion.Euler(15f, 0f, 0f);

    tread.InitSingleTread(linkA);

    var linkB = new GameObject("tread_b");
    linkB.transform.localPosition = new Vector3(0f, 3f, 6f);
    tread.InitSingleTread(linkB);

    Assert.Multiple(() =>
    {
      Assert.That(linkA.transform.localScale, Is.EqualTo(Vector3.one * 2f));
      Assert.That(tread.originalTreadPositions, Is.EqualTo(new[] { new Vector3(0f, 1f, 2f), new Vector3(0f, 3f, 6f) }));
      // LocalTransform scales localPosition by localScale
      Assert.That(tread._treadTargetPoints[0].position, Is.EqualTo(new Vector3(0f, 2f, 4f)));
      Assert.That(tread._treadTargetPoints[0].rotation, Is.EqualTo(Quaternion.Euler(15f, 0f, 0f)));
      Assert.That(tread._treadTargetPoints[1].position, Is.EqualTo(new Vector3(0f, 6f, 12f)));
      // localBounds initialized from first point (0,1,2) +/- 0.5 X, then encapsulated (0,3,6) +/- 0.5 X
      Assert.That(tread.localBounds.min, Is.EqualTo(new Vector3(-0.5f, 1f, 2f)));
      Assert.That(tread.localBounds.max, Is.EqualTo(new Vector3(0.5f, 3f, 6f)));
      Assert.That(tread._movingTreads, Has.Count.EqualTo(2));
      Assert.That(tread._treadTargetPointMap[tread._movingTreads[0]], Is.EqualTo(0));
      Assert.That(tread._treadTargetPointMap[tread._movingTreads[1]], Is.EqualTo(1));
      Assert.That(tread._treadProgress[tread._movingTreads[0]], Is.EqualTo(0f));
      Assert.That(tread._treadProgress[tread._movingTreads[1]], Is.EqualTo(0f));
    });

    // Without controller, falls back to static VehicleLandMovementController.treadRadiusScalar
    tread.vehicleLandMovementController = null!;
    VehicleLandMovementController.treadRadiusScalar = 0.75f;
    var linkC = new GameObject("tread_c");
    linkC.transform.localPosition = new Vector3(0f, 0f, 4f);
    tread.InitSingleTread(linkC);

    Assert.Multiple(() =>
    {
      Assert.That(linkC.transform.localScale, Is.EqualTo(Vector3.one * 0.75f));
      Assert.That(tread._treadTargetPoints[2].position, Is.EqualTo(new Vector3(0f, 0f, 3f)));
    });
  }

  [Test]
  public void GenerateTreads_ReturnsEarlyWhenRequiredReferencesMissing()
  {
    var bounds = new Bounds(Vector3.zero, new Vector3(2f, 2f, 4f));

    var (_, _, noPrefab) = CreateTreadRig();
    noPrefab.treadPrefab = null!;
    noPrefab.GenerateTreads(bounds);
    Assert.That(noPrefab._movingTreads, Is.Empty);

    var (_, _, noController) = CreateTreadRig();
    noController.vehicleLandMovementController = null!;
    noController.GenerateTreads(bounds);
    Assert.That(noController._movingTreads, Is.Empty);

    var (_, _, noParent) = CreateTreadRig();
    noParent.treadParent = null!;
    noParent.GenerateTreads(bounds);
    Assert.That(noParent._movingTreads, Is.Empty);
  }

  [Test]
  public void GenerateTreads_BuildsExpectedLoopConfiguresHullCollidersAndFiltersNonTreads()
  {
    var (_, _, tread) = CreateTreadRig("treads_left");
    // Use a separate "treads" container matching Awake() so CenterObj stays on tread.transform
    // (NOTE: when treadParent == tread.transform, AllowTreadsObject("Treads_CenterObj") falsely matches CenterObj).
    tread.treadParent = CreateChild(tread.transform, "treads").transform;
    // Add a non-tread child and a destroyed child that must be excluded from hull generation input
    var nonTread = CreateChild(tread.treadParent, "decoration_bolt");

    var validMeshCollider = new GameObject("raw_hull").AddComponent<MeshCollider>();
    _hullMeshColliderFactory = _ => new List<MeshCollider?> { null, validMeshCollider };

    var bounds = new Bounds(Vector3.zero, new Vector3(4f, 2f, 2.5f));
    var expectedHorizontal = Mathf.Max(1, Mathf.RoundToInt(bounds.size.z / MovingTreadComponent.treadPointDistanceZ));
    var expectedTotal = expectedHorizontal * 2 + MovingTreadComponent._treadFrontLocalPoints.Count + MovingTreadComponent._treadBackLocalPoints.Count;

    tread.GenerateTreads(bounds);

    Assert.Multiple(() =>
    {
      Assert.That(tread.vehicleLocalBounds, Is.EqualTo(bounds));
      Assert.That(tread.treadParent.localRotation, Is.EqualTo(Quaternion.identity));
      Assert.That(tread.treadParent.localScale, Is.EqualTo(Vector3.one));
      Assert.That(tread._movingTreads, Has.Count.EqualTo(expectedTotal));
      Assert.That(tread._treadTargetPoints, Has.Count.EqualTo(expectedTotal));
      Assert.That(tread.CenterObj != null, Is.True);
      Assert.That(tread.CenterObj!.transform.localPosition, Is.EqualTo(tread.localBounds.center));
      Assert.That(HullGenerateCalls, Has.Count.EqualTo(1));
      Assert.That(HullGenerateCalls[0].TargetParent, Is.SameAs(tread.treadParent.gameObject));
      Assert.That(HullGenerateCalls[0].Offset, Is.EqualTo(Vector3.zero));
      Assert.That(HullGenerateCalls[0].DistanceThreshold, Is.EqualTo(50f));
      Assert.That(HullGenerateCalls[0].ChildGameObjects, Has.Count.EqualTo(expectedTotal));
      Assert.That(HullGenerateCalls[0].ChildGameObjects, Does.Not.Contain(nonTread));
      Assert.That(HullGenerateCalls[0].ChildGameObjects, Does.Not.Contain(tread.CenterObj));

      Assert.That(validMeshCollider.transform.parent, Is.SameAs(tread.treadParent));
      Assert.That(validMeshCollider.transform.localRotation, Is.EqualTo(Quaternion.identity));
      Assert.That(validMeshCollider.gameObject.layer, Is.EqualTo(LayerHelpers.PieceLayer));
      Assert.That(validMeshCollider.gameObject.name, Is.EqualTo($"{PrefabNames.ConvexTreadCollider}_left"));
      var expectedInclude = (1 << LayerMap["terrain"]) | (1 << LayerMap["piece"]) | (1 << LayerMap["Default"]) | (1 << LayerMap["static_solid"]);
      Assert.That(validMeshCollider.includeLayers.value, Is.EqualTo(expectedInclude));
      Assert.That(validMeshCollider.excludeLayers.value, Is.EqualTo(LayerHelpers.RamColliderExcludeLayers.value));
      Assert.That(validMeshCollider.isTrigger, Is.False);
      Assert.That(HullUpdateBoundsCalls[tread.convexHullComponent!], Is.EqualTo(1));
    });
  }

  [Test]
  public void GenerateTreads_UsesRightSideColliderNameAndClampsTinyBoundsToOneHorizontalLink()
  {
    var (_, _, tread) = CreateTreadRig("treads_right");
    var validMeshCollider = new GameObject("raw_hull_r").AddComponent<MeshCollider>();
    _hullMeshColliderFactory = _ => new List<MeshCollider?> { validMeshCollider };

    var tinyBounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 0.1f));
    var expectedTotal = 2 + MovingTreadComponent._treadFrontLocalPoints.Count + MovingTreadComponent._treadBackLocalPoints.Count;

    tread.GenerateTreads(tinyBounds);

    Assert.Multiple(() =>
    {
      Assert.That(tread._movingTreads, Has.Count.EqualTo(expectedTotal));
      Assert.That(validMeshCollider.gameObject.name, Is.EqualTo($"{PrefabNames.ConvexTreadCollider}_right"));
    });
  }

  [Test]
  public void GenerateConvexHullForCurrentTreads_LogsErrorAndSkipsWhenNoTreadObjectsFound()
  {
    var (_, _, tread) = CreateTreadRig("treads_left");
    CreateChild(tread.treadParent, "non_matching_child");

    InvokeLifecycle(tread, "GenerateConvexHullForCurrentTreads");

    Assert.Multiple(() =>
    {
      Assert.That(HullGenerateCalls, Is.Empty);
      Assert.That(LoggedErrors, Has.Count.EqualTo(1));
      Assert.That(LoggedErrors[0], Does.Contain("could not find any generated tread objects"));
    });
  }

  // =========================================================================
  // FixedUpdate & UpdateAllTreads
  // =========================================================================

  [Test]
  public void FixedUpdate_SkipsWhenDisabledAndGuardsMissingControllerAndCountMismatch()
  {
    var (_, _, tread) = CreateTreadRig();
    var controller = tread.vehicleLandMovementController;

    // Setting enabled = false triggers OnDisable() in NUnity; verify FixedUpdate skips while disabled
    // (even with mismatched target points, no error should be logged).
    tread.enabled = false;
    tread._treadTargetPoints.Add(new MovingTreadComponent.LocalTransform { position = Vector3.one, rotation = Quaternion.identity });
    tread.FixedUpdate();
    Assert.That(LoggedErrors, Is.Empty);

    // Re-enable (triggers OnEnable -> CleanUpRuntimeState), add a tread, and test missing controller guard
    tread.enabled = true;
    var link = new GameObject("tread_0");
    tread.InitSingleTread(link);
    var rb = tread._movingTreads[0];
    tread.SetSpeed(1f);

    tread.vehicleLandMovementController = null!;
    tread.FixedUpdate();
    Assert.Multiple(() =>
    {
      Assert.That(tread._treadProgress[rb], Is.EqualTo(0f));
      Assert.That(_physics.GetOrCreateState(rb).MoveCalls, Is.EqualTo(0));
    });

    // Restore controller, induce count mismatch -> logs error and returns
    tread.vehicleLandMovementController = controller;
    tread._treadTargetPoints.Add(new MovingTreadComponent.LocalTransform { position = Vector3.one, rotation = Quaternion.identity });
    tread.FixedUpdate();

    Assert.Multiple(() =>
    {
      Assert.That(LoggedErrors, Has.Count.EqualTo(1));
      Assert.That(LoggedErrors[0], Does.Contain("Tread TargetPoints"));
      Assert.That(_physics.GetOrCreateState(rb).MoveCalls, Is.EqualTo(0));
    });
  }

  [Test]
  public void UpdateAllTreads_InterpolatesForwardAndBackwardWithWraparoundAndSkipsDestroyedBody()
  {
    var (_, _, tread) = CreateTreadRig();
    tread.treadParent.position = new Vector3(10f, 0f, 0f);
    tread.treadParent.rotation = Quaternion.identity;

    var link0 = new GameObject("tread_0");
    link0.transform.localPosition = new Vector3(0f, 0f, 0f);
    link0.transform.localRotation = Quaternion.identity;

    var link1 = new GameObject("tread_1");
    link1.transform.localPosition = new Vector3(0f, 0f, 2f);
    link1.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

    var link2 = new GameObject("tread_2");
    link2.transform.localPosition = new Vector3(0f, 2f, 2f);
    link2.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

    tread.InitSingleTread(link0);
    tread.InitSingleTread(link1);
    tread.InitSingleTread(link2);

    var rb0 = tread._movingTreads[0];
    var rb1 = tread._movingTreads[1];
    var rb2 = tread._movingTreads[2];
    UnityEngine.Object.Destroy(rb2);

    _unity.Registry.FixedDeltaTime = 0.25f;
    tread.SetSpeed(2f); // delta progress = 0.5 per step
    tread.SetDirection(true);

    tread.FixedUpdate();

    // Forward: rb0 targets index 0 (10,0,0), prev wraps to index 2 (10,2,2), lerp 0.5 => (10,1,1)
    // Forward: rb1 targets index 1 (10,0,2), prev index 0 (10,0,0), lerp 0.5 => (10,0,1)
    var state0 = _physics.GetOrCreateState(rb0);
    var state1 = _physics.GetOrCreateState(rb1);
    Assert.Multiple(() =>
    {
      Assert.That(tread._treadProgress[rb0], Is.EqualTo(0.5f).Within(1e-5f));
      Assert.That(state0.PendingPosition, Is.EqualTo(new Vector3(10f, 1f, 1f)));
      Assert.That(state1.PendingPosition, Is.EqualTo(new Vector3(10f, 0f, 1f)));
      Assert.That(state0.MoveCalls, Is.EqualTo(1));
      Assert.That(state1.MoveCalls, Is.EqualTo(1));
      Assert.That(_physics.GetOrCreateState(rb2).MoveCalls, Is.EqualTo(0));
    });

    // Backward: rb0 targets mirrored index 2 (10,2,2), prev wraps to index 0 (10,0,0), progress 1.0 => (10,2,2)
    tread.SetDirection(false);
    tread.UpdateAllTreads();

    Assert.Multiple(() =>
    {
      Assert.That(tread._treadProgress[rb0], Is.EqualTo(1f).Within(1e-5f));
      Assert.That(state0.PendingPosition, Is.EqualTo(new Vector3(10f, 2f, 2f)));
      Assert.That(state0.MoveCalls, Is.EqualTo(2));
    });

    // Next tick exceeds 1.0 => progress resets to 0f cleanly
    tread.UpdateAllTreads();
    Assert.Multiple(() =>
    {
      Assert.That(tread._treadProgress[rb0], Is.EqualTo(0f).Within(1e-5f));
      Assert.That(state0.MoveCalls, Is.EqualTo(3));
    });
  }
}
