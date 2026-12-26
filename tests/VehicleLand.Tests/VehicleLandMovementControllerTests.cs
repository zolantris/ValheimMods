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
using Zolantris.ModUtils.Interfaces;

namespace VehicleLand.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleLandMovementControllerTests
{
  private const string HarmonyId = "com.valheimvehicles.tests.vehicleland.movement_controller";
  private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
  private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;

  // Saved static state
  private float _origTreadRadiusScalar;
  private Func<string, int> _origNameToLayerProvider = null!;
  private Func<int, string> _origLayerToNameProvider = null!;
  private Func<string[], int> _origGetMaskProvider = null!;
  private int _origPhysicalLayerMask;

  // Per-test physics & stub state
  private static Vector3 _fakeGravity = new(0f, -9.81f, 0f);
  private static readonly List<(Rigidbody Body, Vector3 Force, ForceMode Mode)> RecordedForces = new();
  private static readonly List<(Rigidbody Body, Vector3 Torque, ForceMode Mode)> RecordedTorques = new();
  private static readonly Dictionary<Rigidbody, CollisionDetectionMode> BodyCollisionModes = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<Rigidbody, float> BodyMaxAngularVelocities = new(RefEq<Rigidbody>.Instance);
  private static readonly Dictionary<PhysicsMaterial, PhysicsMaterialState> MaterialStates = new(RefEq<PhysicsMaterial>.Instance);
  private static readonly Dictionary<Collision, int> CollisionContactCounts = new(RefEq<Collision>.Instance);
  private static readonly Dictionary<uint, FakeHitData> FakeHitsById = new();
  private static readonly FieldInfo RaycastHitFaceIdField = typeof(RaycastHit).GetField("m_FaceID", AnyInstance)!;
  private static readonly FieldInfo RaycastHitDistanceField = typeof(RaycastHit).GetField("m_Distance", AnyInstance)!;
  private static readonly FieldInfo RaycastHitNormalField = typeof(RaycastHit).GetField("m_Normal", AnyInstance)!;
  private static uint _nextHitId = 1;
  private static Func<Vector3, Vector3, RaycastHit[], float, int, QueryTriggerInteraction, int>? _raycastHandler;
  private static readonly List<Vector3> RaycastOrigins = new();
  private static readonly List<(MovingTreadComponent Component, Bounds Bounds)> GenerateTreadCalls = new();
  private static readonly List<(MovingTreadComponent Component, bool Forward)> TreadDirectionCalls = new();
  private static readonly List<(MovingTreadComponent Component, float Speed)> TreadSpeedCalls = new();
  private static Collider? _colliderWithNullTransform;
  private static Transform? _transformWithNullRoot;
  private static bool _suppressTreadGenerate = true;

  private sealed class RefEq<T> : IEqualityComparer<T> where T : class
  {
    public static readonly RefEq<T> Instance = new();
    public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
    public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
  }

  private sealed class PhysicsMaterialState
  {
    public string Name = string.Empty;
    public float DynamicFriction;
    public float StaticFriction;
    public float Bounciness;
    public PhysicsMaterialCombine BounceCombine;
    public PhysicsMaterialCombine FrictionCombine;
  }

  private sealed class FakeHitData
  {
    public Collider? Collider;
    public float Distance;
    public Vector3 Normal;
  }

  private sealed class DummyBasePiecesController : BasePiecesController { }

  private sealed class VehicleRig
  {
    public GameObject Root = null!;
    public Rigidbody Body = null!;
    public VehicleLandMovementController Controller = null!;
    public Transform WheelParent = null!;
    public Transform TreadsParent = null!;
    public Transform RotationEnginesParent = null!;
    public Transform LeftTreadTransform = null!;
    public Transform RightTreadTransform = null!;
    public MovingTreadComponent LeftTread = null!;
    public MovingTreadComponent RightTread = null!;
    public GameObject LeftCenter = null!;
    public GameObject RightCenter = null!;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _unity.Registry.FixedDeltaTime = 0.02f;

    _origTreadRadiusScalar = VehicleLandMovementController.treadRadiusScalar;
    _origNameToLayerProvider = LayerHelpers.NameToLayerProvider;
    _origLayerToNameProvider = LayerHelpers.LayerToNameProvider;
    _origGetMaskProvider = LayerHelpers.GetMaskProvider;
    _origPhysicalLayerMask = LayerHelpers.PhysicalLayerMask;
    LayerHelpers.NameToLayerProvider = _ => 0;
    LayerHelpers.LayerToNameProvider = _ => "Default";
    LayerHelpers.GetMaskProvider = _ => 1;
    LayerHelpers.PhysicalLayerMask = 1;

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
      VehicleLandMovementController.treadRadiusScalar = _origTreadRadiusScalar;
      LayerHelpers.NameToLayerProvider = _origNameToLayerProvider;
      LayerHelpers.LayerToNameProvider = _origLayerToNameProvider;
      LayerHelpers.GetMaskProvider = _origGetMaskProvider;
      LayerHelpers.PhysicalLayerMask = _origPhysicalLayerMask;
      _unity.Dispose();
    }
  }

  private static void ResetHookState()
  {
    _fakeGravity = new Vector3(0f, -9.81f, 0f);
    RecordedForces.Clear();
    RecordedTorques.Clear();
    BodyCollisionModes.Clear();
    BodyMaxAngularVelocities.Clear();
    MaterialStates.Clear();
    CollisionContactCounts.Clear();
    FakeHitsById.Clear();
    _nextHitId = 1;
    _raycastHandler = null;
    RaycastOrigins.Clear();
    GenerateTreadCalls.Clear();
    TreadDirectionCalls.Clear();
    TreadSpeedCalls.Clear();
    _colliderWithNullTransform = null;
    _transformWithNullRoot = null;
    _suppressTreadGenerate = true;
  }

  private void PatchBoundaries()
  {
    // MovingTreadComponent lifecycle/visual hooks
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), "Awake"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), "Start"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), nameof(MovingTreadComponent.GenerateTreads)), nameof(Tread_GenerateTreads_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), nameof(MovingTreadComponent.SetDirection)), nameof(Tread_SetDirection_Prefix));
    PatchPrefix(AccessTools.Method(typeof(MovingTreadComponent), nameof(MovingTreadComponent.SetSpeed)), nameof(Tread_SetSpeed_Prefix));

    // Physics.gravity & RaycastNonAlloc
    PatchStrip(AccessTools.PropertyGetter(typeof(Physics), nameof(Physics.gravity)), nameof(Physics_GetGravity_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Physics), nameof(Physics.gravity)), nameof(Physics_SetGravity_Prefix));
    PatchStrip(
      AccessTools.Method(
        typeof(Physics),
        nameof(Physics.RaycastNonAlloc),
        new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit[]), typeof(float), typeof(int), typeof(QueryTriggerInteraction) }),
      nameof(Physics_RaycastNonAlloc_Prefix));

    // RaycastHit properties
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.collider)), nameof(RaycastHit_GetCollider_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.distance)), nameof(RaycastHit_GetDistance_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(RaycastHit), nameof(RaycastHit.normal)), nameof(RaycastHit_GetNormal_Prefix));

    // Collision.contactCount
    PatchStrip(AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contactCount)), nameof(Collision_GetContactCount_Prefix));

    // Rigidbody force, torque, collisionDetectionMode, maxAngularVelocity
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) }), nameof(Body_AddForce_Prefix));
    PatchStrip(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddTorque), new[] { typeof(Vector3), typeof(ForceMode) }), nameof(Body_AddTorque_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(Body_GetCollisionDetectionMode_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.collisionDetectionMode)), nameof(Body_SetCollisionDetectionMode_Prefix));
    PatchStrip(AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.maxAngularVelocity)), nameof(Body_GetMaxAngularVelocity_Prefix));
    PatchStrip(AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.maxAngularVelocity)), nameof(Body_SetMaxAngularVelocity_Prefix));

    // PhysicsMaterial construction & properties (override RigidbodyHarnessModule's no-op setters)
    PatchStrip(AccessTools.Method(typeof(PhysicsMaterial), "Internal_CreateDynamicsMaterial"), nameof(PhysicsMaterial_Create_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.dynamicFriction)), nameof(PhysicsMaterial_GetDynamicFriction_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.dynamicFriction)), nameof(PhysicsMaterial_SetDynamicFriction_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.staticFriction)), nameof(PhysicsMaterial_GetStaticFriction_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.staticFriction)), nameof(PhysicsMaterial_SetStaticFriction_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounciness)), nameof(PhysicsMaterial_GetBounciness_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounciness)), nameof(PhysicsMaterial_SetBounciness_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounceCombine)), nameof(PhysicsMaterial_GetBounceCombine_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.bounceCombine)), nameof(PhysicsMaterial_SetBounceCombine_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertyGetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.frictionCombine)), nameof(PhysicsMaterial_GetFrictionCombine_Prefix), Priority.First);
    PatchStrip(AccessTools.PropertySetter(typeof(PhysicsMaterial), nameof(PhysicsMaterial.frictionCombine)), nameof(PhysicsMaterial_SetFrictionCombine_Prefix), Priority.First);

    // Targeted null-transform / null-root edge cases for ground hit filtering (run before NUnity prefixes)
    PatchPrefix(AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform)), nameof(Component_GetTransform_Prefix), Priority.First);
    PatchPrefix(AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.root)), nameof(Transform_GetRoot_Prefix), Priority.First);
  }

  private void PatchPrefix(MethodBase? target, string prefixName, int priority = Priority.Normal)
  {
    if (target == null) return;
    var hm = new HarmonyMethod(typeof(VehicleLandMovementControllerTests), prefixName) { priority = priority };
    _harmony.Patch(target, prefix: hm);
  }

  private void PatchStrip(MethodBase? target, string prefixName, int priority = Priority.Normal)
  {
    if (target == null) return;
    var hm = new HarmonyMethod(typeof(VehicleLandMovementControllerTests), prefixName) { priority = priority };
    _harmony.Patch(
      target,
      prefix: hm,
      transpiler: new HarmonyMethod(typeof(VehicleLandMovementControllerTests), nameof(StripOriginalBody)));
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

  private static bool Tread_GenerateTreads_Prefix(MovingTreadComponent __instance, Bounds bounds)
  {
    GenerateTreadCalls.Add((__instance, bounds));
    return !_suppressTreadGenerate;
  }

  private static bool Tread_SetDirection_Prefix(MovingTreadComponent __instance, bool isDirectionForward)
  {
    TreadDirectionCalls.Add((__instance, isDirectionForward));
    return true;
  }

  private static bool Tread_SetSpeed_Prefix(MovingTreadComponent __instance, float speed)
  {
    TreadSpeedCalls.Add((__instance, speed));
    return true;
  }

  private static bool Physics_GetGravity_Prefix(ref Vector3 __result)
  {
    __result = _fakeGravity;
    return false;
  }

  private static bool Physics_SetGravity_Prefix(Vector3 value)
  {
    _fakeGravity = value;
    return false;
  }

  private static bool Physics_RaycastNonAlloc_Prefix(
    Vector3 origin,
    Vector3 direction,
    RaycastHit[] results,
    float maxDistance,
    int layerMask,
    QueryTriggerInteraction queryTriggerInteraction,
    ref int __result)
  {
    RaycastOrigins.Add(origin);
    __result = _raycastHandler != null
      ? _raycastHandler(origin, direction, results, maxDistance, layerMask, queryTriggerInteraction)
      : 0;
    return false;
  }

  private static uint GetHitId(in RaycastHit hit)
  {
    return (uint)RaycastHitFaceIdField.GetValue(hit)!;
  }

  private static bool RaycastHit_GetCollider_Prefix(ref RaycastHit __instance, ref Collider? __result)
  {
    __result = FakeHitsById.TryGetValue(GetHitId(in __instance), out var data) ? data.Collider : null;
    return false;
  }

  private static bool RaycastHit_GetDistance_Prefix(ref RaycastHit __instance, ref float __result)
  {
    __result = FakeHitsById.TryGetValue(GetHitId(in __instance), out var data)
      ? data.Distance
      : (float)RaycastHitDistanceField.GetValue(__instance)!;
    return false;
  }

  private static bool RaycastHit_GetNormal_Prefix(ref RaycastHit __instance, ref Vector3 __result)
  {
    __result = FakeHitsById.TryGetValue(GetHitId(in __instance), out var data)
      ? data.Normal
      : (Vector3)RaycastHitNormalField.GetValue(__instance)!;
    return false;
  }

  private static bool Collision_GetContactCount_Prefix(Collision __instance, ref int __result)
  {
    __result = CollisionContactCounts.TryGetValue(__instance, out var count) ? count : 0;
    return false;
  }

  private static bool Body_AddForce_Prefix(Rigidbody __instance, Vector3 force, ForceMode mode)
  {
    RecordedForces.Add((__instance, force, mode));
    return false;
  }

  private static bool Body_AddTorque_Prefix(Rigidbody __instance, Vector3 torque, ForceMode mode)
  {
    RecordedTorques.Add((__instance, torque, mode));
    return false;
  }

  private static bool Body_GetCollisionDetectionMode_Prefix(Rigidbody __instance, ref CollisionDetectionMode __result)
  {
    __result = BodyCollisionModes.TryGetValue(__instance, out var mode) ? mode : CollisionDetectionMode.Discrete;
    return false;
  }

  private static bool Body_SetCollisionDetectionMode_Prefix(Rigidbody __instance, CollisionDetectionMode value)
  {
    BodyCollisionModes[__instance] = value;
    return false;
  }

  private static bool Body_GetMaxAngularVelocity_Prefix(Rigidbody __instance, ref float __result)
  {
    __result = BodyMaxAngularVelocities.TryGetValue(__instance, out var val) ? val : 7f;
    return false;
  }

  private static bool Body_SetMaxAngularVelocity_Prefix(Rigidbody __instance, float value)
  {
    BodyMaxAngularVelocities[__instance] = value;
    return false;
  }

  private static bool PhysicsMaterial_Create_Prefix(PhysicsMaterial mat, string name)
  {
    MaterialStates[mat] = new PhysicsMaterialState { Name = name };
    return false;
  }

  private static PhysicsMaterialState GetMaterialState(PhysicsMaterial mat)
  {
    if (!MaterialStates.TryGetValue(mat, out var state))
    {
      state = new PhysicsMaterialState();
      MaterialStates[mat] = state;
    }
    return state;
  }

  private static bool PhysicsMaterial_GetDynamicFriction_Prefix(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetMaterialState(__instance).DynamicFriction;
    return false;
  }

  private static bool PhysicsMaterial_SetDynamicFriction_Prefix(PhysicsMaterial __instance, float value)
  {
    GetMaterialState(__instance).DynamicFriction = value;
    return false;
  }

  private static bool PhysicsMaterial_GetStaticFriction_Prefix(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetMaterialState(__instance).StaticFriction;
    return false;
  }

  private static bool PhysicsMaterial_SetStaticFriction_Prefix(PhysicsMaterial __instance, float value)
  {
    GetMaterialState(__instance).StaticFriction = value;
    return false;
  }

  private static bool PhysicsMaterial_GetBounciness_Prefix(PhysicsMaterial __instance, ref float __result)
  {
    __result = GetMaterialState(__instance).Bounciness;
    return false;
  }

  private static bool PhysicsMaterial_SetBounciness_Prefix(PhysicsMaterial __instance, float value)
  {
    GetMaterialState(__instance).Bounciness = value;
    return false;
  }

  private static bool PhysicsMaterial_GetBounceCombine_Prefix(PhysicsMaterial __instance, ref PhysicsMaterialCombine __result)
  {
    __result = GetMaterialState(__instance).BounceCombine;
    return false;
  }

  private static bool PhysicsMaterial_SetBounceCombine_Prefix(PhysicsMaterial __instance, PhysicsMaterialCombine value)
  {
    GetMaterialState(__instance).BounceCombine = value;
    return false;
  }

  private static bool PhysicsMaterial_GetFrictionCombine_Prefix(PhysicsMaterial __instance, ref PhysicsMaterialCombine __result)
  {
    __result = GetMaterialState(__instance).FrictionCombine;
    return false;
  }

  private static bool PhysicsMaterial_SetFrictionCombine_Prefix(PhysicsMaterial __instance, PhysicsMaterialCombine value)
  {
    GetMaterialState(__instance).FrictionCombine = value;
    return false;
  }

  private static bool Component_GetTransform_Prefix(Component __instance, ref Transform? __result)
  {
    if (_colliderWithNullTransform != null && ReferenceEquals(__instance, _colliderWithNullTransform))
    {
      __result = null;
      return false;
    }
    return true;
  }

  private static bool Transform_GetRoot_Prefix(Transform __instance, ref Transform? __result)
  {
    if (_transformWithNullRoot != null && ReferenceEquals(__instance, _transformWithNullRoot))
    {
      __result = null;
      return false;
    }
    return true;
  }

  private static RaycastHit MakeFakeHit(Collider? collider, float distance, Vector3 normal)
  {
    var id = _nextHitId++;
    FakeHitsById[id] = new FakeHitData
    {
      Collider = collider,
      Distance = distance,
      Normal = normal
    };
    object boxed = default(RaycastHit);
    RaycastHitFaceIdField.SetValue(boxed, id);
    RaycastHitDistanceField.SetValue(boxed, distance);
    RaycastHitNormalField.SetValue(boxed, normal);
    return (RaycastHit)boxed;
  }

  private static Collision MakeCollision(int contactCount)
  {
    var collision = (Collision)RuntimeHelpers.GetUninitializedObject(typeof(Collision));
    CollisionContactCounts[collision] = contactCount;
    return collision;
  }

  private static void InvokePrivate(object target, string methodName, params object?[] args)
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

  private static GameObject CreateChild(Transform parent, string name, Vector3 localPos = default)
  {
    var child = new GameObject(name);
    child.transform.SetParent(parent, false);
    child.transform.localPosition = localPos;
    return child;
  }

  private static void AttachFullTreadHierarchy(GameObject root, out Transform wheels, out Transform treads, out Transform rotEngines, out Transform left, out Transform right)
  {
    var vm = CreateChild(root.transform, "vehicle_movement");
    wheels = CreateChild(vm.transform, "wheels").transform;
    treads = CreateChild(vm.transform, "treads").transform;
    rotEngines = CreateChild(vm.transform, "rotation_engines").transform;
    left = CreateChild(treads, "treads_left", new Vector3(-2f, 0f, 0f)).transform;
    right = CreateChild(treads, "treads_right", new Vector3(2f, 0f, 0f)).transform;
  }

  private VehicleRig CreateReadyRig(bool startBraked = false)
  {
    var root = new GameObject("LandVehicle");
    root.SetActive(false);

    var body = root.AddComponent<Rigidbody>();
    AttachFullTreadHierarchy(root, out var wheels, out var treads, out var rotEngines, out var leftTr, out var rightTr);

    var controller = root.AddComponent<VehicleLandMovementController>();
    controller.StartBraked = startBraked;

    InvokePrivate(controller, "Awake");
    controller.Initialize(new Bounds(Vector3.zero, new Vector3(4f, 2f, 6f)));

    var leftCenter = new GameObject("LeftCenter");
    leftCenter.transform.position = leftTr.position;
    controller.treadsLeftMovingComponent.CenterObj = leftCenter;
    controller.treadsLeftMovingComponent.localBounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 6f));

    var rightCenter = new GameObject("RightCenter");
    rightCenter.transform.position = rightTr.position;
    controller.treadsRightMovingComponent.CenterObj = rightCenter;
    controller.treadsRightMovingComponent.localBounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 6f));

    RecordedForces.Clear();
    RecordedTorques.Clear();
    GenerateTreadCalls.Clear();
    TreadDirectionCalls.Clear();
    TreadSpeedCalls.Clear();
    RaycastOrigins.Clear();

    return new VehicleRig
    {
      Root = root,
      Body = body,
      Controller = controller,
      WheelParent = wheels,
      TreadsParent = treads,
      RotationEnginesParent = rotEngines,
      LeftTreadTransform = leftTr,
      RightTreadTransform = rightTr,
      LeftTread = controller.treadsLeftMovingComponent,
      RightTread = controller.treadsRightMovingComponent,
      LeftCenter = leftCenter,
      RightCenter = rightCenter
    };
  }

  private static Vector3 SumForces(Rigidbody body)
  {
    var sum = Vector3.zero;
    foreach (var entry in RecordedForces)
    {
      if (ReferenceEquals(entry.Body, body)) sum += entry.Force;
    }
    return sum;
  }

  private static Vector3 SumTorques(Rigidbody body)
  {
    var sum = Vector3.zero;
    foreach (var entry in RecordedTorques)
    {
      if (ReferenceEquals(entry.Body, body)) sum += entry.Torque;
    }
    return sum;
  }

  private static void SetGroundHits(Collider collider, Vector3 leftNormal, Vector3 rightNormal)
  {
    _raycastHandler = (origin, _, results, _, _, _) =>
    {
      var normal = origin.x < 0f ? leftNormal : rightNormal;
      results[0] = MakeFakeHit(collider, 0.5f, normal);
      return 1;
    };
  }

  private static Collider CreateGroundCollider(string name = "Ground")
  {
    var groundGo = new GameObject(name);
    return groundGo.AddComponent<BoxCollider>();
  }

  // =========================================================================
  // Lifecycle: Awake, OnEnable, OnDisable, OnCollisionEnter/Stay
  // =========================================================================

  [Test]
  public void Awake_DiscoversHierarchyCreatesMaterialConfiguresBodyAndInitializesTreads()
  {
    var root = new GameObject("Vehicle");
    root.SetActive(false);
    var body = root.AddComponent<Rigidbody>();
    AttachFullTreadHierarchy(root, out var wheels, out var treads, out var rotEngines, out var leftTr, out var rightTr);

    var controller = root.AddComponent<VehicleLandMovementController>();
    controller.dynamicFriction = 0.02f;
    controller.staticFriction = 0.08f;
    controller.StartBraked = true;

    InvokePrivate(controller, "Awake");

    Assert.Multiple(() =>
    {
      Assert.That(controller.vehicleRootBody, Is.SameAs(body));
      Assert.That(controller.wheelParent, Is.SameAs(wheels));
      Assert.That(controller.treadsParent, Is.SameAs(treads));
      Assert.That(controller.rotationEnginesParent, Is.SameAs(rotEngines));
      Assert.That(controller.forwardDirection, Is.SameAs(root.transform));
      Assert.That(controller.treadsLeftTransform, Is.SameAs(leftTr));
      Assert.That(controller.treadsRightTransform, Is.SameAs(rightTr));
      Assert.That(controller.treadPhysicMaterial != null, Is.True);
      var matState = GetMaterialState(controller.treadPhysicMaterial!);
      Assert.That(matState.DynamicFriction, Is.EqualTo(0.02f));
      Assert.That(matState.StaticFriction, Is.EqualTo(0.08f));
      Assert.That(matState.Bounciness, Is.EqualTo(0f));
      Assert.That(matState.BounceCombine, Is.EqualTo(PhysicsMaterialCombine.Minimum));
      Assert.That(matState.FrictionCombine, Is.EqualTo(PhysicsMaterialCombine.Multiply));
      Assert.That(controller.IsBraking, Is.True);
      Assert.That(body.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));
      Assert.That(body.collisionDetectionMode, Is.EqualTo(CollisionDetectionMode.ContinuousDynamic));
      Assert.That(body.maxAngularVelocity, Is.EqualTo(8f));
      Assert.That(controller.treadsLeftMovingComponent != null, Is.True);
      Assert.That(controller.treadsRightMovingComponent != null, Is.True);
      Assert.That(controller.treadsLeftMovingComponent!.treadParent, Is.SameAs(leftTr));
      Assert.That(controller.treadsRightMovingComponent!.treadParent, Is.SameAs(rightTr));
      Assert.That(controller.treadsLeftMovingComponent.vehicleLandMovementController, Is.SameAs(controller));
      Assert.That(controller.treadsRightMovingComponent.vehicleLandMovementController, Is.SameAs(controller));
      Assert.That(GetPrivateField<bool>(controller, "_isTreadsInitialized"), Is.True);
    });
  }

  [Test]
  public void Awake_PreservesExistingReferencesAndMaterial_AndHandlesMissingHierarchy()
  {
    var root = new GameObject("Vehicle");
    root.SetActive(false);
    var controller = root.AddComponent<VehicleLandMovementController>();

    var customForward = new GameObject("Fwd").transform;
    var customWheels = new GameObject("W").transform;
    var customTreads = new GameObject("T").transform;
    var customRot = new GameObject("R").transform;
    var customLeft = new GameObject("L").transform;
    var customRight = new GameObject("Ri").transform;
    var customMat = new PhysicsMaterial("ExistingMat");

    controller.forwardDirection = customForward;
    controller.wheelParent = customWheels;
    controller.treadsParent = customTreads;
    controller.rotationEnginesParent = customRot;
    controller.treadsLeftTransform = customLeft;
    controller.treadsRightTransform = customRight;
    controller.treadPhysicMaterial = customMat;

    // Also verify existing MovingTreadComponent is reused (not duplicated)
    var existingLeft = customLeft.gameObject.AddComponent<MovingTreadComponent>();
    var existingRight = customRight.gameObject.AddComponent<MovingTreadComponent>();

    InvokePrivate(controller, "Awake");

    Assert.Multiple(() =>
    {
      Assert.That(controller.vehicleRootBody == null, Is.True);
      Assert.That(controller.forwardDirection, Is.SameAs(customForward));
      Assert.That(controller.wheelParent, Is.SameAs(customWheels));
      Assert.That(controller.treadsParent, Is.SameAs(customTreads));
      Assert.That(controller.rotationEnginesParent, Is.SameAs(customRot));
      Assert.That(controller.treadPhysicMaterial, Is.SameAs(customMat));
      Assert.That(controller.treadsLeftMovingComponent, Is.SameAs(existingLeft));
      Assert.That(controller.treadsRightMovingComponent, Is.SameAs(existingRight));
      Assert.That(controller.IsBraking, Is.False);
    });

    // Vehicle without tread transforms leaves _isTreadsInitialized false
    var bare = new GameObject("BareVehicle");
    bare.SetActive(false);
    var bareCtrl = bare.AddComponent<VehicleLandMovementController>();
    InvokePrivate(bareCtrl, "Awake");
    Assert.Multiple(() =>
    {
      Assert.That(bareCtrl.forwardDirection, Is.SameAs(bare.transform));
      Assert.That(GetPrivateField<bool>(bareCtrl, "_isTreadsInitialized"), Is.False);
    });
  }

  [Test]
  public void OnEnable_And_OnDisable_ReinitializeAndDestroyTreads()
  {
    var rig = CreateReadyRig();
    var leftComp = rig.LeftTread;
    var rightComp = rig.RightTread;

    // Re-enabling reuses cached moving tread components and reconfigures body
    rig.Body.maxAngularVelocity = 1f;
    InvokePrivate(rig.Controller, "OnEnable");
    Assert.Multiple(() =>
    {
      Assert.That(rig.Body.maxAngularVelocity, Is.EqualTo(8f));
      Assert.That(rig.Controller.treadsLeftMovingComponent, Is.SameAs(leftComp));
      Assert.That(rig.Controller.treadsRightMovingComponent, Is.SameAs(rightComp));
    });

    // Disabling destroys both MovingTreadComponents
    InvokePrivate(rig.Controller, "OnDisable");
    Assert.Multiple(() =>
    {
      Assert.That(leftComp == null, Is.True);
      Assert.That(rightComp == null, Is.True);
    });

    // Second disable with already-destroyed treads is a safe no-op
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "OnDisable"));
  }

  [Test]
  public void OnCollisionEnter_And_OnCollisionStay_ResetGroundTouchOnlyWhenContactsPositive()
  {
    var rig = CreateReadyRig();
    var noContacts = MakeCollision(0);
    var withContacts = MakeCollision(2);

    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 5f);
    InvokePrivate(rig.Controller, "OnCollisionEnter", noContacts);
    Assert.That(GetPrivateField<float>(rig.Controller, "_lastGroundTouchElapsed"), Is.EqualTo(5f));

    InvokePrivate(rig.Controller, "OnCollisionEnter", withContacts);
    Assert.That(GetPrivateField<float>(rig.Controller, "_lastGroundTouchElapsed"), Is.EqualTo(0f));

    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 4f);
    InvokePrivate(rig.Controller, "OnCollisionStay", noContacts);
    Assert.That(GetPrivateField<float>(rig.Controller, "_lastGroundTouchElapsed"), Is.EqualTo(4f));

    InvokePrivate(rig.Controller, "OnCollisionStay", withContacts);
    Assert.That(GetPrivateField<float>(rig.Controller, "_lastGroundTouchElapsed"), Is.EqualTo(0f));
  }

  // =========================================================================
  // Bounds, Initialize, Interface Members & Collectors
  // =========================================================================

  [Test]
  public void GetVehicleFrameBounds_ClampsMinimumAndMaximumDimensions()
  {
    var rig = CreateReadyRig();
    rig.Controller.maxTreadWidth = 8f;
    rig.Controller.maxTreadLength = 12f;

    var normal = rig.Controller.GetVehicleFrameBounds(new Bounds(Vector3.one, new Vector3(4f, 2f, 6f)));
    Assert.Multiple(() =>
    {
      Assert.That(normal.center, Is.EqualTo(Vector3.one));
      Assert.That(normal.size, Is.EqualTo(new Vector3(4f, 2f, 6f)));
    });

    var tooSmall = rig.Controller.GetVehicleFrameBounds(new Bounds(Vector3.zero, new Vector3(0.5f, 0.01f, 0.2f)));
    Assert.That(tooSmall.size, Is.EqualTo(new Vector3(2f, 0.05f, 2f)));

    var tooLarge = rig.Controller.GetVehicleFrameBounds(new Bounds(Vector3.zero, new Vector3(20f, 3f, 30f)));
    Assert.That(tooLarge.size, Is.EqualTo(new Vector3(8f, 3f, 12f)));

    var mixed = rig.Controller.GetVehicleFrameBounds(new Bounds(Vector3.zero, new Vector3(1f, 0.01f, 25f)));
    Assert.That(mixed.size, Is.EqualTo(new Vector3(2f, 0.05f, 12f)));
  }

  [Test]
  public void Initialize_HandlesNullAndExplicitBoundsPositionsTreadsAndInvokesCallback()
  {
    var rig = CreateReadyRig();
    var callbackCount = 0;
    rig.Controller.OnWheelsInitialized = () => callbackCount++;
    rig.Controller.wheelBottomOffset = -1.5f;
    rig.Controller.treadWidthXScale = 1.25f;
    rig.Controller.accelerationType = VehicleLandMovementController.AccelerationType.High;

    // Default null bounds -> (0,0,0) size (4,4,4)
    rig.Controller.Initialize(null);
    Assert.Multiple(() =>
    {
      Assert.That(callbackCount, Is.EqualTo(1));
      Assert.That(rig.Controller.currentVehicleFrameBounds.size, Is.EqualTo(new Vector3(4f, 4f, 4f)));
      Assert.That(rig.LeftTreadTransform.position, Is.EqualTo(new Vector3(-2f, -3.5f, 0f)));
      Assert.That(rig.RightTreadTransform.position, Is.EqualTo(new Vector3(2f, -3.5f, 0f)));
      Assert.That(rig.LeftTreadTransform.localScale, Is.EqualTo(new Vector3(1.25f, 1f, 1f)));
      Assert.That(rig.RightTreadTransform.localScale, Is.EqualTo(new Vector3(1.25f, 1f, 1f)));
      Assert.That(GenerateTreadCalls, Has.Count.EqualTo(2));
      Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(1f));
    });

    // Missing moving tread components still position transforms without throwing
    GenerateTreadCalls.Clear();
    rig.Controller.treadsLeftMovingComponent = null!;
    rig.Controller.treadsRightMovingComponent = null!;
    Assert.DoesNotThrow(() => rig.Controller.Initialize(new Bounds(Vector3.zero, new Vector3(6f, 2f, 8f))));
    Assert.Multiple(() =>
    {
      Assert.That(callbackCount, Is.EqualTo(2));
      Assert.That(GenerateTreadCalls, Is.Empty);
    });

    // Missing tread transforms exit UpdateTreads cleanly
    rig.Controller.treadsLeftTransform = null!;
    Assert.DoesNotThrow(() => rig.Controller.Initialize(new Bounds(Vector3.zero, new Vector3(4f, 2f, 4f))));
    Assert.That(callbackCount, Is.EqualTo(3));
  }

  [Test]
  public void InterfaceMembers_And_ReadinessProperties_DelegateCorrectly()
  {
    var rig = CreateReadyRig();
    ILandVehicleController iface = rig.Controller;
    var fwd = new GameObject("CustomFwd").transform;

    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsVehicleReady, Is.True);
      Assert.That(iface.HasMovingTreads, Is.True);
    });

    iface.InputMovement = 0.5f;
    iface.InputTurnForce = -0.75f;
    iface.MaxNeutralTurnRate = 90f;
    iface.MaxMovingTurnRate = 55f;
    iface.WheelBottomOffset = -2f;
    iface.TreadWidthXScale = 1.5f;
    iface.MaxTreadLength = 25f;
    iface.MaxTreadWidth = 10f;
    iface.ForwardDirection = fwd;
    iface.UpdateAccelerationValues((int)VehicleLandMovementController.AccelerationType.Low, false);
    iface.Initialize(new Bounds(Vector3.zero, new Vector3(5f, 2f, 7f)));

    Assert.Multiple(() =>
    {
      Assert.That(iface.InputMovement, Is.EqualTo(0.5f));
      Assert.That(iface.InputTurnForce, Is.EqualTo(-0.75f));
      Assert.That(iface.MaxNeutralTurnRate, Is.EqualTo(90f));
      Assert.That(iface.MaxMovingTurnRate, Is.EqualTo(55f));
      Assert.That(iface.WheelBottomOffset, Is.EqualTo(-2f));
      Assert.That(iface.TreadWidthXScale, Is.EqualTo(1.5f));
      Assert.That(iface.MaxTreadLength, Is.EqualTo(25f));
      Assert.That(iface.MaxTreadWidth, Is.EqualTo(10f));
      Assert.That(iface.ForwardDirection, Is.SameAs(fwd));
      Assert.That(iface.AccelerationTier, Is.EqualTo((int)VehicleLandMovementController.AccelerationType.Low));
      Assert.That(rig.Controller.currentVehicleFrameBounds.size, Is.EqualTo(new Vector3(5f, 2f, 7f)));
    });

    // HasMovingTreads requires both components
    rig.Controller.treadsRightMovingComponent = null!;
    Assert.That(iface.HasMovingTreads, Is.False);
    rig.Controller.treadsLeftMovingComponent = null!;
    Assert.That(iface.HasMovingTreads, Is.False);

    // IsVehicleReady becomes false if any required piece is missing
    rig.Controller.treadsRightTransform = null!;
    Assert.That(rig.Controller.IsVehicleReady, Is.False);
  }

  [Test]
  public void CollectTreadConvexHullColliders_GuardsNullsAndCollectsBothSides()
  {
    var rig = CreateReadyRig();
    ILandVehicleController iface = rig.Controller;

    Assert.DoesNotThrow(() => iface.CollectTreadConvexHullColliders(null!));

    var results = new List<MeshCollider>();
    // Both convexHullComponent null
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.Empty);

    // Null collider list on left, valid list with null entry on right
    var leftHull = rig.LeftTread.gameObject.AddComponent<ConvexHullAPI>();
    var rightHull = rig.RightTread.gameObject.AddComponent<ConvexHullAPI>();
    leftHull.convexHullMeshColliders = null!;
    var rightCollider = new GameObject("RightHullMesh").AddComponent<MeshCollider>();
    rightHull.convexHullMeshColliders = new List<MeshCollider> { null!, rightCollider };
    rig.LeftTread.convexHullComponent = leftHull;
    rig.RightTread.convexHullComponent = rightHull;

    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.EqualTo(new[] { rightCollider }));

    // Valid list on left too
    var leftCollider = new GameObject("LeftHullMesh").AddComponent<MeshCollider>();
    leftHull.convexHullMeshColliders = new List<MeshCollider> { leftCollider, null! };
    results.Clear();
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.EqualTo(new[] { leftCollider, rightCollider }));

    // Null moving components
    rig.Controller.treadsLeftMovingComponent = null!;
    rig.Controller.treadsRightMovingComponent = null!;
    results.Clear();
    iface.CollectTreadConvexHullColliders(results);
    Assert.That(results, Is.Empty);
  }

  // =========================================================================
  // Inputs, Brakes, Acceleration & Geometry Helpers
  // =========================================================================

  [Test]
  public void UpdateAccelerationValues_MapsAllTiersAndDefaultFallback()
  {
    var rig = CreateReadyRig();

    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.Stop);
    Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(0f));

    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.Low);
    Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(0.4f));

    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.Medium);
    Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(0.7f));

    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.High);
    Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(1f));

    rig.Controller.UpdateAccelerationValues((VehicleLandMovementController.AccelerationType)99);
    Assert.That(GetPrivateField<float>(rig.Controller, "_currentAccelerationScale"), Is.EqualTo(0.7f));
  }

  [Test]
  public void SetInputMovement_And_SetTurnInput_ApplyDeadZoneAndClamp()
  {
    var rig = CreateReadyRig();

    rig.Controller.SetInputMovement(0.02f);
    Assert.That(rig.Controller.inputMovement, Is.EqualTo(0f));
    rig.Controller.SetInputMovement(-0.024f);
    Assert.That(rig.Controller.inputMovement, Is.EqualTo(0f));
    rig.Controller.SetInputMovement(0.5f);
    Assert.That(rig.Controller.inputMovement, Is.EqualTo(0.5f));
    rig.Controller.SetInputMovement(2.5f);
    Assert.That(rig.Controller.inputMovement, Is.EqualTo(1f));
    rig.Controller.SetInputMovement(-3f);
    Assert.That(rig.Controller.inputMovement, Is.EqualTo(-1f));

    rig.Controller.SetTurnInput(0.02f);
    Assert.That(rig.Controller.inputTurnForce, Is.EqualTo(0f));
    rig.Controller.SetTurnInput(-0.6f);
    Assert.That(rig.Controller.inputTurnForce, Is.EqualTo(-0.6f));
    rig.Controller.SetTurnInput(5f);
    Assert.That(rig.Controller.inputTurnForce, Is.EqualTo(1f));
    rig.Controller.SetTurnInput(-5f);
    Assert.That(rig.Controller.inputTurnForce, Is.EqualTo(-1f));
  }

  [Test]
  public void BrakeControls_And_Override_BehaveProperly()
  {
    var rig = CreateReadyRig(startBraked: false);

    Assert.That(rig.Controller.IsBraking, Is.False);
    rig.Controller.ToggleBrake();
    Assert.That(rig.Controller.IsBraking, Is.True);
    rig.Controller.ToggleBrake();
    Assert.That(rig.Controller.IsBraking, Is.False);
    rig.Controller.SetBrake(true);
    Assert.That(rig.Controller.IsBraking, Is.True);

    rig.Controller.IsBrakeOverride = true;
    rig.Controller.IsBreakOverride_Value = false;
    Assert.That(rig.Controller.IsBraking, Is.False);
    rig.Controller.IsBreakOverride_Value = true;
    Assert.That(rig.Controller.IsBraking, Is.True);
  }

  [Test]
  public void HelperQueries_HandleMissingForwardDirectionTreadsAndBody()
  {
    var rig = CreateReadyRig();
    VehicleLandMovementController.treadRadiusScalar = 1.75f;
    Assert.That(rig.Controller.GetWheelRadiusScalar(), Is.EqualTo(1.75f));

    // UpdateControls returns cleanly whether UseInputControls is false or true
    rig.Controller.UseInputControls = false;
    Assert.DoesNotThrow(() => rig.Controller.UpdateControls());
    rig.Controller.UseInputControls = true;
    Assert.DoesNotThrow(() => rig.Controller.UpdateControls());

    // Invoke private helpers through ApplyGroundPhysics & direct reflection
    rig.Controller.forwardDirection = null!;
    rig.Body.position = new Vector3(10f, 2f, -3f);
    rig.LeftTreadTransform.position = new Vector3(-3f, 0f, 0f);
    rig.RightTreadTransform.position = new Vector3(3f, 0f, 0f);

    var getCenter = rig.Controller.GetType().GetMethod("GetVehicleCenterWorld", AnyInstance)!;
    var getWidth = rig.Controller.GetType().GetMethod("GetCurrentTrackWidth", AnyInstance)!;
    var getDrive = rig.Controller.GetType().GetMethod("GetDriveTransform", AnyInstance)!;

    Assert.Multiple(() =>
    {
      Assert.That((Transform)getDrive.Invoke(rig.Controller, null)!, Is.SameAs(rig.Root.transform));
      Assert.That((Vector3)getCenter.Invoke(rig.Controller, null)!, Is.EqualTo(Vector3.zero));
      Assert.That((float)getWidth.Invoke(rig.Controller, null)!, Is.EqualTo(6f));
    });

    // Coincident treads clamp to minTreadDistances
    rig.LeftTreadTransform.position = Vector3.zero;
    rig.RightTreadTransform.position = Vector3.zero;
    rig.Controller.minTreadDistances = 0.4f;
    Assert.That((float)getWidth.Invoke(rig.Controller, null)!, Is.EqualTo(0.4f));

    // Missing tread falls back to body worldCenterOfMass & frame bounds width (min 1.5f)
    rig.Controller.treadsRightTransform = null!;
    rig.Controller.currentVehicleFrameBounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 4f));
    Assert.Multiple(() =>
    {
      Assert.That((Vector3)getCenter.Invoke(rig.Controller, null)!, Is.EqualTo(new Vector3(10f, 2f, -3f)));
      Assert.That((float)getWidth.Invoke(rig.Controller, null)!, Is.EqualTo(1.5f));
    });

    // Missing body falls back to transform.position
    rig.Root.transform.position = new Vector3(4f, 5f, 6f);
    rig.Controller.vehicleRootBody = null!;
    Assert.That((Vector3)getCenter.Invoke(rig.Controller, null)!, Is.EqualTo(new Vector3(4f, 5f, 6f)));
  }

  // =========================================================================
  // Ground Detection
  // =========================================================================

  [Test]
  public void UpdateIsOnGround_NoHits_RespectsGracePeriod()
  {
    var rig = CreateReadyRig();
    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 0f);
    _raycastHandler = (_, _, _, _, _, _) => 0;

    // 0 -> 0.02 < 0.05 -> still grounded
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.True);

    // 0.02 -> 0.04 < 0.05 -> still grounded
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.True);

    // 0.04 -> 0.06 >= 0.05 -> airborne
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.False);
  }

  [Test]
  public void UpdateIsOnGround_SingleAndDualHits_AveragesNormalsAndResetsTimer()
  {
    var rig = CreateReadyRig();
    var ground = CreateGroundCollider();
    var leftNormal = new Vector3(0.2f, 1f, 0f).normalized;
    var rightNormal = new Vector3(-0.2f, 1f, 0f).normalized;

    // Left hit only
    _raycastHandler = (origin, _, results, _, _, _) =>
    {
      if (origin.x < 0f)
      {
        results[0] = MakeFakeHit(ground, 0.5f, leftNormal);
        return 1;
      }
      return 0;
    };
    rig.Controller.UpdateIsOnGround();
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsOnGround, Is.True);
      Assert.That(GetPrivateField<float>(rig.Controller, "_lastGroundTouchElapsed"), Is.EqualTo(0f));
      Assert.That(GetPrivateField<Vector3>(rig.Controller, "_currentGroundNormal"), Is.EqualTo(leftNormal));
    });

    // Right hit only
    _raycastHandler = (origin, _, results, _, _, _) =>
    {
      if (origin.x > 0f)
      {
        results[0] = MakeFakeHit(ground, 0.5f, rightNormal);
        return 1;
      }
      return 0;
    };
    rig.Controller.UpdateIsOnGround();
    Assert.That(GetPrivateField<Vector3>(rig.Controller, "_currentGroundNormal"), Is.EqualTo(rightNormal));

    // Both hits -> averaged normalized (straight up)
    SetGroundHits(ground, leftNormal, rightNormal);
    rig.Controller.UpdateIsOnGround();
    var avg = GetPrivateField<Vector3>(rig.Controller, "_currentGroundNormal");
    Assert.Multiple(() =>
    {
      Assert.That(avg.x, Is.EqualTo(0f).Within(0.0001f));
      Assert.That(avg.y, Is.EqualTo(1f).Within(0.0001f));
      Assert.That(avg.z, Is.EqualTo(0f).Within(0.0001f));
    });
  }

  [Test]
  public void UpdateIsOnGround_SortsHitsAndFiltersNullColliderNullTransformSelfAndPieceControllerRoots()
  {
    var rig = CreateReadyRig();
    var selfChild = CreateChild(rig.Root.transform, "SelfChild");
    var selfCollider = selfChild.AddComponent<BoxCollider>();

    var pieceRoot = new GameObject("PieceRoot");
    var pieceChild = CreateChild(pieceRoot.transform, "PieceChild");
    var pieceCtrl = pieceRoot.AddComponent<DummyBasePiecesController>();
    var pieceCollider = pieceChild.AddComponent<BoxCollider>();
    rig.Controller.pieceController = pieceCtrl;

    var nullTransformCollider = new GameObject("NullTransformCollider").AddComponent<BoxCollider>();
    _colliderWithNullTransform = nullTransformCollider;

    var validNormal = new Vector3(0f, 0.8f, 0.6f).normalized;
    var closerBadNormal = new Vector3(1f, 0f, 0f);
    var ground = CreateGroundCollider();

    // Out-of-order hits: farther valid ground should be chosen after filtering closer invalid/self/piece hits
    _raycastHandler = (_, _, results, _, _, _) =>
    {
      results[0] = MakeFakeHit(ground, 1.2f, validNormal);
      results[1] = MakeFakeHit(null, 0.1f, closerBadNormal);
      results[2] = MakeFakeHit(nullTransformCollider, 0.2f, closerBadNormal);
      results[3] = MakeFakeHit(selfCollider, 0.3f, closerBadNormal);
      results[4] = MakeFakeHit(pieceCollider, 0.4f, closerBadNormal);
      return 5;
    };

    rig.Controller.UpdateIsOnGround();
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsOnGround, Is.True);
      Assert.That(GetPrivateField<Vector3>(rig.Controller, "_currentGroundNormal"), Is.EqualTo(validNormal));
    });

    // All hits invalid -> remains airborne
    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 10f);
    _raycastHandler = (_, _, results, _, _, _) =>
    {
      results[0] = MakeFakeHit(selfCollider, 0.2f, Vector3.up);
      results[1] = MakeFakeHit(pieceCollider, 0.3f, Vector3.up);
      return 2;
    };
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.False);

    // Hit whose transform.root returns null is NOT ignored
    var orphanGround = CreateGroundCollider("OrphanGround");
    _transformWithNullRoot = orphanGround.transform;
    _raycastHandler = (_, _, results, _, _, _) =>
    {
      results[0] = MakeFakeHit(orphanGround, 0.3f, Vector3.up);
      return 1;
    };
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.True);

    // Null moving tread components skip raycast cleanly
    _transformWithNullRoot = null;
    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 10f);
    rig.Controller.treadsLeftMovingComponent = null!;
    rig.Controller.treadsRightMovingComponent = null!;
    rig.Controller.UpdateIsOnGround();
    Assert.That(rig.Controller.IsOnGround, Is.False);
  }

  // =========================================================================
  // Physics: Airborne, Idle Stop, Ground Drive, Stability & Client Updates
  // =========================================================================

  [Test]
  public void ApplyAirbornePhysics_HandlesNullBodyAndAppliesGravityDragAndAngularDamping()
  {
    var rig = CreateReadyRig();
    rig.Controller.vehicleRootBody = null!;
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "ApplyAirbornePhysics"));
    Assert.That(RecordedForces, Is.Empty);

    rig.Controller.vehicleRootBody = rig.Body;
    rig.Body.linearVelocity = new Vector3(10f, -4f, 0f);
    rig.Body.angularVelocity = new Vector3(0f, 2f, -4f);

    InvokePrivate(rig.Controller, "ApplyAirbornePhysics");

    var expectedForce = _fakeGravity * 1.5f + (-rig.Body.linearVelocity * 0.02f);
    var expectedTorque = -rig.Body.angularVelocity * 0.5f;
    Assert.Multiple(() =>
    {
      Assert.That(SumForces(rig.Body), Is.EqualTo(expectedForce));
      Assert.That(SumTorques(rig.Body), Is.EqualTo(expectedTorque));
    });
  }

  [Test]
  public void ApplyGroundPhysics_NoBodyReturnsEarly()
  {
    var rig = CreateReadyRig();
    rig.Controller.vehicleRootBody = null!;
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "ApplyGroundPhysics"));
    Assert.That(RecordedForces, Is.Empty);
  }

  [Test]
  public void ApplyGroundPhysics_IdleStop_OnSlopeAndFlatGround_AndStopTier()
  {
    var rig = CreateReadyRig();
    rig.Controller.IsOnGround = true;
    var slopeNormal = new Vector3(0f, 0.8f, 0.6f).normalized;
    SetPrivateField(rig.Controller, "_currentGroundNormal", slopeNormal);
    rig.Body.linearVelocity = new Vector3(2f, 0f, 3f);
    rig.Body.angularVelocity = new Vector3(0f, 1.5f, 0f);
    rig.Controller.inputMovement = 0f;
    rig.Controller.inputTurnForce = 0f;

    // First idle tick calls BeginIdleStop and applies slope counter-force + groundedDownforce
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.Multiple(() =>
    {
      Assert.That(GetPrivateField<bool>(rig.Controller, "_wasIdleLastFixedUpdate"), Is.True);
      Assert.That(GetPrivateField<float>(rig.Controller, "_idleStopElapsed"), Is.EqualTo(0f));
      Assert.That(rig.Controller.IsTurningInPlace, Is.False);
      Assert.That(rig.Controller.currentLeftTargetSpeed, Is.EqualTo(0f));
      Assert.That(rig.Controller.currentRightTargetSpeed, Is.EqualTo(0f));
      Assert.That(rig.Controller.currentLeftForce, Is.EqualTo(0f));
      Assert.That(rig.Controller.currentRightForce, Is.EqualTo(0f));
      Assert.That(RecordedForces, Has.Count.EqualTo(2));
    });

    // Subsequent idle tick advances elapsed and reduces planar/yaw velocity
    RecordedForces.Clear();
    _unity.Registry.FixedDeltaTime = 1.5f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.Multiple(() =>
    {
      Assert.That(GetPrivateField<float>(rig.Controller, "_idleStopElapsed"), Is.EqualTo(1.5f).Within(0.001f));
      Assert.That(rig.Body.angularVelocity.y, Is.EqualTo(0.75f).Within(0.01f));
    });

    // Clamps elapsed to IdleStopDurationSeconds (3s) -> full stop
    _unity.Registry.FixedDeltaTime = 5f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.Multiple(() =>
    {
      Assert.That(GetPrivateField<float>(rig.Controller, "_idleStopElapsed"), Is.EqualTo(3f).Within(0.001f));
      Assert.That(rig.Body.angularVelocity.y, Is.EqualTo(0f).Within(0.001f));
    });

    // Flat ground idle stop skips slope counter-force (only downforce applied)
    RecordedForces.Clear();
    SetPrivateField(rig.Controller, "_currentGroundNormal", Vector3.up);
    rig.Controller.inputMovement = 0f;
    rig.Controller.inputTurnForce = 0f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.That(RecordedForces, Has.Count.EqualTo(1));
    Assert.That(RecordedForces[0].Force, Is.EqualTo(-Vector3.up * rig.Controller.groundedDownforce));

    // Stop acceleration tier zeroes effective moveInput/turnInput so target track speeds remain 0
    // (Note: IsIdleInput() checks raw inputMovement/inputTurnForce rather than zeroed locals — reported as a bug.)
    RecordedForces.Clear();
    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.Stop);
    rig.Controller.inputMovement = 1f;
    rig.Controller.inputTurnForce = 1f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.currentLeftTargetSpeed, Is.EqualTo(0f));
      Assert.That(rig.Controller.currentRightTargetSpeed, Is.EqualTo(0f));
      Assert.That(rig.Controller.IsTurningInPlace, Is.False);
    });
  }

  [Test]
  public void ApplyGroundPhysics_BrakingEntersIdleStop_AndMovingTransitionsOut()
  {
    var rig = CreateReadyRig();
    rig.Controller.IsOnGround = true;
    SetPrivateField(rig.Controller, "_currentGroundNormal", Vector3.up);
    rig.Controller.inputMovement = 1f;
    rig.Controller.SetBrake(true);

    // Braking forces idle stop even with non-zero input
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.That(GetPrivateField<bool>(rig.Controller, "_wasIdleLastFixedUpdate"), Is.True);

    // Releasing brake with active input ends idle stop and drives forward
    RecordedForces.Clear();
    rig.Controller.SetBrake(false);
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.Multiple(() =>
    {
      Assert.That(GetPrivateField<bool>(rig.Controller, "_wasIdleLastFixedUpdate"), Is.False);
      Assert.That(rig.Controller.currentLeftTargetSpeed, Is.EqualTo(rig.Controller.maxForwardSpeed).Within(0.001f));
      Assert.That(rig.Controller.currentRightTargetSpeed, Is.EqualTo(rig.Controller.maxForwardSpeed).Within(0.001f));
      Assert.That(SumForces(rig.Body).z, Is.GreaterThan(0f));
    });
  }

  [Test]
  public void ApplyGroundPhysics_NotOnGroundUsesUpNormal_AndDegenerateForwardRightFallbacks()
  {
    var rig = CreateReadyRig();
    rig.Controller.IsOnGround = false;
    rig.Controller.inputMovement = 1f;
    rig.Controller.inputTurnForce = 0f;

    // Point forwardDirection straight up so ProjectOnPlane(rawForward, Vector3.up) is zero
    var upFwd = new GameObject("UpFwd").transform;
    upFwd.rotation = Quaternion.Euler(-90f, 0f, 0f);
    rig.Controller.forwardDirection = upFwd;
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "ApplyGroundPhysics"));
    Assert.That(SumForces(rig.Body).z, Is.GreaterThan(0f));

    // Roll forwardDirection 90 deg around forward axis so rawRight points straight up -> driveRight fallback
    RecordedForces.Clear();
    var rolledFwd = new GameObject("RolledFwd").transform;
    rolledFwd.rotation = Quaternion.Euler(0f, 0f, 90f);
    rig.Controller.forwardDirection = rolledFwd;
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "ApplyGroundPhysics"));
    Assert.That(SumForces(rig.Body).z, Is.GreaterThan(0f));
  }

  [Test]
  public void ApplyGroundPhysics_TurningInPlace_AppliesNeutralTurnBoostAndTranslationDamping()
  {
    var rig = CreateReadyRig();
    rig.Controller.IsOnGround = true;
    SetPrivateField(rig.Controller, "_currentGroundNormal", Vector3.up);
    rig.Controller.inputMovement = 0f;
    rig.Controller.inputTurnForce = 1f;
    rig.Body.linearVelocity = new Vector3(1f, 0f, 2f);

    InvokePrivate(rig.Controller, "ApplyGroundPhysics");

    var expectedYawRate = rig.Controller.maxNeutralTurnRate * rig.Controller.neutralTurnBoost;
    var expectedHalfTrack = rig.Controller.currentTrackWidth * 0.5f;
    var expectedDelta = expectedYawRate * Mathf.Deg2Rad * expectedHalfTrack;

    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsTurningInPlace, Is.True);
      Assert.That(rig.Controller.currentLeftTargetSpeed, Is.EqualTo(-expectedDelta).Within(0.01f));
      Assert.That(rig.Controller.currentRightTargetSpeed, Is.EqualTo(expectedDelta).Within(0.01f));
      Assert.That(rig.Controller.currentLeftForce, Is.EqualTo(rig.Controller.currentLeftTargetSpeed));
      Assert.That(rig.Controller.currentRightForce, Is.EqualTo(rig.Controller.currentRightTargetSpeed));
      // Translation damping pulls strongly against (1, 0, 2) velocity
      Assert.That(SumForces(rig.Body).x, Is.LessThan(-5f));
      Assert.That(SumForces(rig.Body).z, Is.LessThan(-10f));
      // Positive yaw torque applied (no yaw damping because |turnInput| >= 0.05)
      Assert.That(SumTorques(rig.Body).y, Is.GreaterThan(0f));
    });
  }

  [Test]
  public void ApplyGroundPhysics_UphillBoost_AntiReverse_OverspeedBrake_AndMovingTurn()
  {
    var rig = CreateReadyRig();
    rig.Controller.IsOnGround = true;
    rig.Controller.UpdateAccelerationValues(VehicleLandMovementController.AccelerationType.High);

    // Uphill forward + anti-reverse (moving backwards while pressing forward)
    var uphillNormal = new Vector3(0f, 0.8f, -0.6f).normalized; // forward tilts upward (+Y)
    SetPrivateField(rig.Controller, "_currentGroundNormal", uphillNormal);
    rig.Controller.inputMovement = 1f;
    rig.Controller.inputTurnForce = 0.5f;
    rig.Body.linearVelocity = new Vector3(0f, -2f, -3f);
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    var uphillForwardForce = SumForces(rig.Body);
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsTurningInPlace, Is.False);
      Assert.That(uphillForwardForce.z, Is.GreaterThan(rig.Controller.maxForwardAcceleration));
      Assert.That(rig.Controller.currentRightTargetSpeed, Is.GreaterThan(rig.Controller.currentLeftTargetSpeed));
    });

    // Forward overspeed brake on flat ground
    RecordedForces.Clear();
    SetPrivateField(rig.Controller, "_currentGroundNormal", Vector3.up);
    rig.Body.linearVelocity = new Vector3(0f, 0f, rig.Controller.maxForwardSpeed + 5f);
    rig.Controller.inputMovement = 1f;
    rig.Controller.inputTurnForce = 0f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.That(SumForces(rig.Body).z, Is.LessThan(-rig.Controller.maxForwardAcceleration));

    // Uphill reverse + anti-reverse (moving forward while pressing reverse)
    RecordedForces.Clear();
    var reverseUphillNormal = new Vector3(0f, 0.8f, 0.6f).normalized; // forward tilts downward (-Y), reverse is uphill
    SetPrivateField(rig.Controller, "_currentGroundNormal", reverseUphillNormal);
    rig.Controller.inputMovement = -1f;
    rig.Controller.inputTurnForce = -0.5f;
    rig.Body.linearVelocity = new Vector3(0f, -2f, 3f);
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.That(SumForces(rig.Body).z, Is.LessThan(-rig.Controller.maxReverseAcceleration));

    // Reverse overspeed brake on flat ground
    RecordedForces.Clear();
    SetPrivateField(rig.Controller, "_currentGroundNormal", Vector3.up);
    rig.Body.linearVelocity = new Vector3(0f, 0f, -(rig.Controller.maxReverseSpeed + 5f));
    rig.Controller.inputMovement = -1f;
    rig.Controller.inputTurnForce = 0f;
    InvokePrivate(rig.Controller, "ApplyGroundPhysics");
    Assert.That(SumForces(rig.Body).z, Is.GreaterThan(rig.Controller.maxReverseAcceleration));
  }

  [Test]
  public void ApplyAngularStability_DampsYawOnlyBelowTurnThreshold_AndStabilizesRollPitch()
  {
    var rig = CreateReadyRig();
    rig.Body.angularVelocity = new Vector3(1f, 2f, -1f);
    rig.Controller.inputTurnForce = 0f;

    InvokePrivate(rig.Controller, "ApplyAngularStability", 0f);
    var torqueNoTurn = SumTorques(rig.Body);
    Assert.Multiple(() =>
    {
      Assert.That(torqueNoTurn.x, Is.LessThan(0f));
      Assert.That(torqueNoTurn.y, Is.LessThan(0f));
      Assert.That(torqueNoTurn.z, Is.GreaterThan(0f));
    });

    RecordedTorques.Clear();
    rig.Controller.inputTurnForce = 0.5f;
    InvokePrivate(rig.Controller, "ApplyAngularStability", 20f);
    var torqueWithTurn = SumTorques(rig.Body);
    Assert.Multiple(() =>
    {
      Assert.That(torqueWithTurn.x, Is.LessThan(0f));
      Assert.That(torqueWithTurn.y, Is.EqualTo(0f));
      Assert.That(torqueWithTurn.z, Is.GreaterThan(0f));
    });
  }

  [Test]
  public void ApplyIdleSlopeHold_CoversNullBodySnapAndDampingBranches()
  {
    var rig = CreateReadyRig();
    rig.Controller.idlePlanarSnapSpeed = 0.1f;
    rig.Controller.idleAngularSnapSpeed = 0.1f;

    // Null body early return
    rig.Controller.vehicleRootBody = null!;
    Assert.DoesNotThrow(() => InvokePrivate(rig.Controller, "ApplyIdleSlopeHold", Vector3.zero, Vector3.up, Vector3.up));
    Assert.That(RecordedForces, Is.Empty);

    // Below snap thresholds -> projects velocity onto normal and zeros yaw angular velocity
    rig.Controller.vehicleRootBody = rig.Body;
    rig.Body.linearVelocity = new Vector3(0.05f, -3f, 0.02f);
    rig.Body.angularVelocity = new Vector3(0.2f, 0.05f, -0.1f);
    InvokePrivate(rig.Controller, "ApplyIdleSlopeHold", new Vector3(0.05f, 0f, 0.02f), Vector3.up, Vector3.up);
    Assert.Multiple(() =>
    {
      Assert.That(rig.Body.linearVelocity, Is.EqualTo(new Vector3(0f, -3f, 0f)));
      Assert.That(rig.Body.angularVelocity, Is.EqualTo(new Vector3(0.2f, 0f, -0.1f)));
    });

    // Above snap thresholds -> applies stick force and yaw damping torque
    rig.Body.angularVelocity = new Vector3(0f, 2f, 0f);
    InvokePrivate(rig.Controller, "ApplyIdleSlopeHold", new Vector3(1f, 0f, 2f), Vector3.up, Vector3.up);
    Assert.Multiple(() =>
    {
      Assert.That(SumForces(rig.Body), Is.EqualTo(-new Vector3(1f, 0f, 2f) * rig.Controller.idleSlopeStickForce));
      Assert.That(SumTorques(rig.Body), Is.EqualTo(-Vector3.up * (2f * rig.Controller.idleHoldYawDamping)));
    });
  }

  [Test]
  public void UpdateTreadVisuals_RespectsToggleNullTreadsAndForwardReverseDirections()
  {
    var rig = CreateReadyRig();
    rig.Controller.currentLeftTargetSpeed = -3.5f;
    rig.Controller.currentRightTargetSpeed = 4.2f;

    rig.Controller.HasVisualTreadAnimation = false;
    rig.Controller.VehicleMovementFixedUpdateAllClients();
    Assert.Multiple(() =>
    {
      Assert.That(TreadDirectionCalls, Is.Empty);
      Assert.That(TreadSpeedCalls, Is.Empty);
    });

    rig.Controller.HasVisualTreadAnimation = true;
    rig.Controller.VehicleMovementFixedUpdateAllClients();
    Assert.Multiple(() =>
    {
      Assert.That(TreadDirectionCalls, Has.Count.EqualTo(2));
      Assert.That(TreadDirectionCalls[0].Forward, Is.False);
      Assert.That(TreadDirectionCalls[1].Forward, Is.True);
      Assert.That(TreadSpeedCalls[0].Speed, Is.EqualTo(3.5f));
      Assert.That(TreadSpeedCalls[1].Speed, Is.EqualTo(4.2f));
    });

    // Null moving components are skipped cleanly
    TreadDirectionCalls.Clear();
    TreadSpeedCalls.Clear();
    rig.Controller.treadsLeftMovingComponent = null!;
    rig.Controller.treadsRightMovingComponent = null!;
    Assert.DoesNotThrow(() => rig.Controller.VehicleMovementFixedUpdateAllClients());
    Assert.That(TreadDirectionCalls, Is.Empty);
  }

  [Test]
  public void VehicleMovementFixedUpdateOwnerClient_GuardsReadyAndKinematic_AndRoutesGroundAirborne()
  {
    var rig = CreateReadyRig();

    // Not ready -> no-op
    SetPrivateField(rig.Controller, "_isVehicleInitialized", false);
    rig.Controller.VehicleMovementFixedUpdateOwnerClient();
    Assert.That(RaycastOrigins, Is.Empty);

    // Kinematic -> no-op
    SetPrivateField(rig.Controller, "_isVehicleInitialized", true);
    rig.Body.isKinematic = true;
    rig.Controller.VehicleMovementFixedUpdateOwnerClient();
    Assert.That(RaycastOrigins, Is.Empty);

    // Grounded -> runs ApplyGroundPhysics
    rig.Body.isKinematic = false;
    var ground = CreateGroundCollider();
    SetGroundHits(ground, Vector3.up, Vector3.up);
    rig.Controller.inputMovement = 0f;
    rig.Controller.inputTurnForce = 0f;
    rig.Controller.VehicleMovementFixedUpdateOwnerClient();
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsOnGround, Is.True);
      Assert.That(GetPrivateField<bool>(rig.Controller, "_wasIdleLastFixedUpdate"), Is.True);
      Assert.That(RecordedForces, Is.Not.Empty);
    });

    // Losing ground while idle -> calls EndIdleStop and ApplyAirbornePhysics
    RecordedForces.Clear();
    _raycastHandler = (_, _, _, _, _, _) => 0;
    SetPrivateField(rig.Controller, "_lastGroundTouchElapsed", 10f);
    rig.Controller.VehicleMovementFixedUpdateOwnerClient();
    Assert.Multiple(() =>
    {
      Assert.That(rig.Controller.IsOnGround, Is.False);
      Assert.That(GetPrivateField<bool>(rig.Controller, "_wasIdleLastFixedUpdate"), Is.False);
      Assert.That(SumForces(rig.Body), Is.EqualTo(_fakeGravity * 1.5f));
    });

    // Already airborne & not idle -> runs ApplyAirbornePhysics cleanly
    RecordedForces.Clear();
    rig.Controller.VehicleMovementFixedUpdateOwnerClient();
    Assert.That(SumForces(rig.Body), Is.EqualTo(_fakeGravity * 1.5f));
  }
}
