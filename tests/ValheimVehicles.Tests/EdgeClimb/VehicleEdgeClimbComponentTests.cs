using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.EdgeClimb;
using ValheimVehicles.Tests.RailSystem;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.EdgeClimb;

[TestFixture]
[NonParallelizable]
public class VehicleEdgeClimbComponentTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private static readonly FieldInfo CachedHullBoundsField =
    typeof(ConvexHullAPI).GetField("_cachedConvexHullBounds", AnyMember)!;
  private static readonly FieldInfo PersistentZdoIdField =
    typeof(VehicleManager).GetField("_persistentZdoId", AnyMember)!;
  private static readonly FieldInfo ZNetInstanceField =
    AccessTools.Field(typeof(ZNet), "m_instance")!;
  private static readonly FieldInfo GameCameraInstanceField =
    AccessTools.Field(typeof(GameCamera), "m_instance") ?? AccessTools.Field(typeof(GameCamera), "s_instance")!;
  private static readonly FieldInfo ZoneSystemInstanceField =
    AccessTools.Field(typeof(ZoneSystem), "m_instance") ?? AccessTools.Field(typeof(ZoneSystem), "s_instance")!;
  private static readonly FieldInfo CharacterNViewField = AccessTools.Field(typeof(Character), "m_nview")!;
  private static readonly FieldInfo CharacterAnimatorField = AccessTools.Field(typeof(Character), "m_animator")!;
  private static readonly FieldInfo CharacterZAnimField = AccessTools.Field(typeof(Character), "m_zanim")!;
  private static readonly FieldInfo CharacterBodyField = AccessTools.Field(typeof(Character), "m_body")!;
  private static readonly FieldInfo PlayerAttachedField = AccessTools.Field(typeof(Player), "m_attached")!;
  private static readonly FieldInfo PlayerAttachPointField = AccessTools.Field(typeof(Player), "m_attachPoint")!;
  private static readonly FieldInfo ZNetViewFunctionsField = AccessTools.Field(typeof(ZNetView), "m_functions")!;
  private static readonly FieldInfo EdgeClimbRpcRegisteredField = typeof(VehicleEdgeClimbComponent).GetField("_rpcRegistered", AnyMember)!;

  private UnityTestHarness _unity = null!;
  private EdgeClimbPhysicsAndAnimHarnessModule _phys = null!;
  private RigidbodyHarnessModule _rb = null!;
  private Harmony? _harmony;

  private object? _prevZNet;
  private object? _prevGameCamera;
  private object? _prevZoneSystem;

  // Stub state for Harmony Valheim boundaries
  private static bool _isDedicated;
  private static bool _isSwimming;
  private static bool _isDead;
  private static bool _isSitting;
  private static bool _inDodge;
  private static bool _isAttached;
  private static bool _nviewValid;
  private static bool _nviewIsOwner;
  private static bool _uiBlocking;
  private static int _attachStartCalls;
  private static int _attachStopCalls;
  private static int _addPlayerToLocalShipCalls;
  private static readonly List<(string Method, object[] Args)> RpcInvocations = new();
  private static readonly List<string> RegisteredRpcs = new();
  private static readonly Dictionary<string, bool> ZAnimBools = new();
  private static readonly Dictionary<string, float> ZAnimFloats = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _phys = new EdgeClimbPhysicsAndAnimHarnessModule();
    _rb = new RigidbodyHarnessModule();
    _unity.UseModule(_phys);
    _unity.UseModule(_rb);

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevGameCamera = GameCameraInstanceField.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField.GetValue(null);

    VehicleManager.VehicleInstances.Clear();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();
    WaterZoneServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();

    _isDedicated = false;
    _isSwimming = true;
    _isDead = false;
    _isSitting = false;
    _inDodge = false;
    _isAttached = false;
    _nviewValid = true;
    _nviewIsOwner = true;
    _uiBlocking = false;
    _attachStartCalls = 0;
    _attachStopCalls = 0;
    _addPlayerToLocalShipCalls = 0;
    RpcInvocations.Clear();
    RegisteredRpcs.Clear();
    ZAnimBools.Clear();
    ZAnimFloats.Clear();

    EdgeClimbTestConfigHelper.EnsureBoundAndReset();

    _harmony = new Harmony($"com.valheimvehicles.tests.edgeclimbcomp.{Guid.NewGuid():N}");
    ApplyValheimStubs();

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);

    var camGo = new GameObject("GameCamera");
    var cam = (GameCamera)FormatterServices.GetUninitializedObject(typeof(GameCamera));
    _unity.Registry.RegisterComponent(camGo, cam);
    GameCameraInstanceField.SetValue(null, cam);

    var zone = (ZoneSystem)FormatterServices.GetUninitializedObject(typeof(ZoneSystem));
    zone.m_waterLevel = 30f;
    ZoneSystemInstanceField.SetValue(null, zone);
  }

  [TearDown]
  public void TearDown()
  {
    if (_harmony != null)
    {
      _harmony.UnpatchAll(_harmony.Id);
    }

    VehicleManager.VehicleInstances.Clear();
    CharacterAnimEvent_Patch.m_animatedHumanoids.Clear();
    WaterZoneServiceRegistry.Reset();
    FabricationServiceRegistry.Reset();

    ZNetInstanceField.SetValue(null, _prevZNet);
    GameCameraInstanceField.SetValue(null, _prevGameCamera);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);
    EdgeClimbTestConfigHelper.EnsureBoundAndReset();

    _unity.Dispose();
  }

  private void ApplyValheimStubs()
  {
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)), nameof(StubIsDedicated));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsSwimming)), nameof(StubIsSwimming));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsDead)), nameof(StubIsDead));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsSitting)), nameof(StubIsSitting));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.InDodge)), nameof(StubInDodge));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.IsAttached)), nameof(StubIsAttached));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AttachStart)), nameof(StubAttachStart));
    PatchPrefix(AccessTools.Method(typeof(Player), nameof(Player.AttachStop)), nameof(StubAttachStop));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)), nameof(StubNViewValid));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)), nameof(StubNViewOwner));
    PatchPrefix(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.InvokeRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      nameof(StubInvokeRpcTarget));

    PatchPrefix(AccessTools.Method(typeof(ZSyncAnimation), nameof(ZSyncAnimation.SetBool), new[] { typeof(string), typeof(bool) }), nameof(StubZAnimSetBool));
    PatchPrefix(AccessTools.Method(typeof(ZSyncAnimation), nameof(ZSyncAnimation.SetFloat), new[] { typeof(string), typeof(float) }), nameof(StubZAnimSetFloat));
    PatchPrefix(AccessTools.Method(typeof(Console), nameof(Console.IsVisible)), nameof(StubUiBlocking));
    PatchPrefix(AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)), nameof(StubReturnFalse));
    PatchPrefix(AccessTools.Method(typeof(VehicleOnboardController), nameof(VehicleOnboardController.AddPlayerToLocalShip)), nameof(StubAddPlayerToLocalShip));
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null || _harmony == null) return;
    if (target is MethodInfo mi && mi.DeclaringType != null && mi.DeclaringType != mi.ReflectedType)
    {
      var paramTypes = Array.ConvertAll(mi.GetParameters(), static p => p.ParameterType);
      target = AccessTools.DeclaredMethod(mi.DeclaringType, mi.Name, paramTypes) ?? target;
    }

    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(VehicleEdgeClimbComponentTests), prefixName));
  }

  private static bool StubIsDedicated(ref bool __result) { __result = _isDedicated; return false; }
  private static bool StubIsSwimming(ref bool __result) { __result = _isSwimming; return false; }
  private static bool StubIsDead(ref bool __result) { __result = _isDead; return false; }
  private static bool StubIsSitting(ref bool __result) { __result = _isSitting; return false; }
  private static bool StubInDodge(ref bool __result) { __result = _inDodge; return false; }
  private static bool StubIsAttached(ref bool __result) { __result = _isAttached; return false; }
  private static bool StubNViewValid(ref bool __result) { __result = _nviewValid; return false; }
  private static bool StubNViewOwner(ref bool __result) { __result = _nviewIsOwner; return false; }
  private static bool StubUiBlocking(ref bool __result) { __result = _uiBlocking; return false; }
  private static bool StubReturnFalse(ref bool __result) { __result = false; return false; }

  private static bool StubAttachStart(Player __instance, Transform attachPoint)
  {
    _attachStartCalls++;
    _isAttached = true;
    PlayerAttachedField.SetValue(__instance, true);
    PlayerAttachPointField.SetValue(__instance, attachPoint);
    return false;
  }

  private static bool StubAttachStop(Player __instance)
  {
    _attachStopCalls++;
    _isAttached = false;
    PlayerAttachedField.SetValue(__instance, false);
    PlayerAttachPointField.SetValue(__instance, null);
    return false;
  }

  private static bool StubInvokeRpcTarget(long targetID, string method, object[] parameters)
  {
    RpcInvocations.Add((method, parameters));
    return false;
  }

  private static bool StubRegisterRpc(string name)
  {
    RegisteredRpcs.Add(name);
    return false;
  }

  private static bool StubZAnimSetBool(string name, bool value)
  {
    ZAnimBools[name] = value;
    return false;
  }

  private static bool StubZAnimSetFloat(string name, float value)
  {
    ZAnimFloats[name] = value;
    return false;
  }

  private static bool StubAddPlayerToLocalShip(Player player)
  {
    _addPlayerToLocalShipCalls++;
    return false;
  }

  private (Player Player, VehicleEdgeClimbComponent Comp, Animator Animator, Rigidbody Body) CreatePlayer(Vector3 worldPos)
  {
    var go = new GameObject("TestPlayer");
    go.transform.position = worldPos;
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);

    var body = go.AddComponent<Rigidbody>();
    CharacterBodyField.SetValue(player, body);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    ZNetViewFunctionsField.SetValue(nview, Activator.CreateInstance(ZNetViewFunctionsField.FieldType));
    _unity.Registry.RegisterComponent(go, nview);
    CharacterNViewField.SetValue(player, nview);

    var anim = (Animator)FormatterServices.GetUninitializedObject(typeof(Animator));
    _unity.Registry.RegisterComponent(go, anim);
    CharacterAnimatorField.SetValue(player, anim);

    var zanim = (ZSyncAnimation)FormatterServices.GetUninitializedObject(typeof(ZSyncAnimation));
    _unity.Registry.RegisterComponent(go, zanim);
    CharacterZAnimField.SetValue(player, zanim);

    var comp = go.AddComponent<VehicleEdgeClimbComponent>();
    return (player, comp, anim, body);
  }

  private (VehicleManager Vehicle, ConvexHullComponent HullComp, MeshCollider HullCol) CreateBoxVehicle(int persistentId, Vector3 worldPos, Vector3 hullSize)
  {
    var rootGo = new GameObject($"Veh_{persistentId}");
    rootGo.transform.position = worldPos;

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    PersistentZdoIdField.SetValue(manager, persistentId);

    var moveGo = new GameObject($"Move_{persistentId}");
    moveGo.transform.SetParent(rootGo.transform, false);
    var body = moveGo.AddComponent<Rigidbody>();
    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(moveGo, movement);
    movement.m_body = body;
    manager.MovementController = movement;

    var piecesGo = new GameObject($"Pieces_{persistentId}");
    piecesGo.transform.SetParent(rootGo.transform, false);
    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    manager.PiecesController = pieces;

    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(piecesGo, onboard);
    pieces.OnboardController = onboard;

    var hullComp = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(piecesGo, hullComp);
    hullComp.parentTransform = moveGo.transform;
    hullComp.convexHullMeshColliders = new List<MeshCollider>();
    hullComp.MovementController = movement;
    pieces.convexHullComponent = hullComp;

    var hullGo = new GameObject("HullBox") { layer = LayerHelpers.CustomRaftLayer };
    hullGo.transform.SetParent(moveGo.transform, false);
    var mc = hullGo.AddComponent<MeshCollider>();
    var bounds = new Bounds(Vector3.zero, hullSize);
    _phys.ConfigureMeshCollider(mc, bounds, enabled: true, withMesh: true);
    hullComp.convexHullMeshColliders.Add(mc);
    CachedHullBoundsField.SetValue(hullComp, bounds);

    VehicleManager.VehicleInstances[persistentId] = manager;
    return (manager, hullComp, mc);
  }

  [Test]
  public void FullClimbFlow_InteractStart_360PerimeterCornerWrap_TopVault_BoardsVehicleAndResetsIK()
  {
    // Hull centered at (0, 31, 0), size (4, 4, 8) -> x in [-2, 2], y in [29, 33], z in [-4, 4]
    var (vehicle, _, _) = CreateBoxVehicle(500, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, animator, _) = CreatePlayer(new Vector3(0f, 30.2f, 5.2f));

    // Interact starts climb from swimming
    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));
    Assert.That(_attachStartCalls, Is.EqualTo(1));
    Assert.That(ZAnimBools["inWater"], Is.False);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.True);
    Assert.That(RpcInvocations, Has.Count.EqualTo(1));
    Assert.That(RpcInvocations[0].Method, Is.EqualTo(VehicleEdgeClimbComponent.RpcSyncStateName));

    // Climb sideways around the +Z face until wrapping around the 90-degree corner onto the -X face!
    EdgeClimbConfig.UseCameraAlignedTraversal.Value = false;
    for (var step = 0; step < 18; step++)
    {
      comp.HandleClimbControls(new Vector3(1f, 0f, 0f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.1f);
    }

    // AttachPoint should have wrapped cleanly onto the -X side (x < -2.1)
    Assert.That(comp.AttachPoint, Is.Not.Null);
    Assert.That(comp.AttachPoint!.localPosition.x, Is.LessThan(-2.1f));

    // Also exercise corner-wrap inset probe directly when standing right on the sharp 90-degree edge (-2, 0, 4)
    var cornerSample = new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(-2.0f, 0.0f, 4.0f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(-2.0f, 31.0f, 4.0f),
      WorldNormal = Vector3.forward,
      Distance = 0.2f
    };
    comp.StopClimb(callAttachStop: true);
    _attachStopCalls = 0;
    Assert.That(comp.TryStartClimb(player, vehicle, cornerSample, EdgeClimbConfig.CreateSnapshot()), Is.True);
    // Tiny horizontal step right off the +Z corner stalls projected travel (< 35%) -> triggers inset corner-wrap onto -X face!
    comp.HandleClimbControls(new Vector3(1f, 0f, 0f), block: false, jump: false, crouch: false, run: false, deltaTime: 0.05f);
    Assert.That(comp.AttachPoint!.localPosition.x, Is.LessThan(-2.2f));

    // UpdateIK writes 4-limb targets & full weights
    comp.UpdateIK(animator);
    var animState = _phys.GetOrCreateAnimatorState(animator);
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(1f));
    Assert.That(animState.PositionWeights[AvatarIKGoal.RightHand], Is.EqualTo(1f));
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftFoot], Is.EqualTo(1f));
    Assert.That(animState.PositionWeights[AvatarIKGoal.RightFoot], Is.EqualTo(1f));

    // Configure walkable deck surface at y = 33 (local y = 2.0)
    var deckGo = new GameObject("Deck") { layer = LayerHelpers.PieceLayer };
    var deckCol = deckGo.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, dir, results, maxDist, mask, qti) =>
    {
      results[0] = _phys.CreateRaycastHit(deckCol, new Vector3(origin.x, 33.0f, origin.z), Vector3.up, 1.0f);
      return 1;
    };

    // Climb upward until reaching top crest -> enters Vaulting
    for (var step = 0; step < 15 && comp.CurrentState == EdgeClimbState.Climbing; step++)
    {
      comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.1f);
    }

    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Vaulting));

    // Step FixedUpdate through vault arc -> completes mantle & calls AddPlayerToLocalShip!
    for (var i = 0; i < 20 && comp.CurrentState == EdgeClimbState.Vaulting; i++)
    {
      _unity.StepFixedUpdate(0.02f);
    }

    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
    Assert.That(_addPlayerToLocalShipCalls, Is.EqualTo(1));
    Assert.That(_attachStopCalls, Is.EqualTo(1));
    Assert.That(player.transform.position.y, Is.EqualTo(33.0f).Within(0.05f));
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.False);
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(0f));
    Assert.That(animState.PositionWeights[AvatarIKGoal.RightFoot], Is.EqualTo(0f));
  }

  [Test]
  public void DetachModes_JumpOff_CrouchDrop_BottomWaterRelease_DamageCancel_AndHullRebuild()
  {
    var (vehicle, hullComp, hullCol) = CreateBoxVehicle(501, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, _, body) = CreatePlayer(new Vector3(0f, 30.2f, 5.2f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    // 1. Back + Jump while mid-wall applies outward + upward push velocity into sea
    Assert.That(comp.Sampler.SampleNearestSurface(vehicle, new Vector3(0f, 30.5f, 5.0f), out var sample), Is.True);
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    comp.HandleClimbControls(new Vector3(0f, 0f, -1f), block: false, jump: true, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
    Assert.That(body.linearVelocity.z, Is.GreaterThan(2.0f));
    Assert.That(body.linearVelocity.y, Is.GreaterThan(2.5f));

    // 1b. Forward + Jump while mid-wall hops FORWARD/INWARD onto the vehicle instead of falling back into sea!
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: true, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
    Assert.That(body.linearVelocity.z, Is.LessThan(-2.5f));
    Assert.That(body.linearVelocity.y, Is.GreaterThan(5.0f));

    // 2. Crouch drop detaches cleanly
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    comp.HandleClimbControls(Vector3.zero, block: false, jump: false, crouch: true, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // 3. Damage above threshold cancels climb; damage below threshold keeps climbing
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    comp.HandleIncomingDamage(2.0f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));
    comp.HandleIncomingDamage(12.0f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // 4. Bottom-edge release when climbing downward
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    for (var i = 0; i < 20 && comp.CurrentState == EdgeClimbState.Climbing; i++)
    {
      comp.HandleClimbControls(new Vector3(0f, 0f, -1f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.1f);
    }
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // 5. Convex hull rebuild mid-climb: valid second hull added -> recovers seamlessly; empty hull -> detaches safely
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    var extraGo = new GameObject("ExtraHull") { layer = LayerHelpers.CustomRaftLayer };
    extraGo.transform.SetParent(hullComp.parentTransform, false);
    var extraCol = extraGo.AddComponent<MeshCollider>();
    _phys.ConfigureMeshCollider(extraCol, new Bounds(new Vector3(0f, 0f, 0f), new Vector3(4f, 4f, 8.2f)), enabled: true, withMesh: true);
    hullComp.convexHullMeshColliders.Add(extraCol);
    comp.HandleClimbControls(Vector3.zero, block: false, jump: false, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));

    // Removing all hulls -> safe detach
    hullComp.convexHullMeshColliders.Clear();
    comp.HandleClimbControls(Vector3.zero, block: false, jump: false, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // Restore hull and verify OnDisable / OnDestroy cleanup
    hullComp.convexHullMeshColliders.Add(hullCol);
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    comp.OnPlayerAttachStop();
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);
    UnityEngine.Object.DestroyImmediate(comp.gameObject);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
  }

  [Test]
  public void BlockedHeadroomAtTopEdge_KeepsPlayerClampedForSidewaysShimmy()
  {
    var (vehicle, _, _) = CreateBoxVehicle(502, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, _, _) = CreatePlayer(new Vector3(0f, 32.5f, 4.5f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    Assert.That(comp.Sampler.SampleNearestSurface(vehicle, new Vector3(0f, 32.8f, 4.5f), out var sample), Is.True);
    Assert.That(comp.TryStartClimb(player, vehicle, sample, cfg), Is.True);

    // Block all deck headroom
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => true;

    comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: false, deltaTime: 0.2f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));
  }

  [Test]
  public void RemoteClientSyncRpc_SimulatesMovementAndIK_AndCleansUpOnIdleOrTimeout()
  {
    var (vehicle, _, _) = CreateBoxVehicle(503, Vector3.zero, new Vector3(4f, 4f, 8f));
    var (player, comp, animator, _) = CreatePlayer(new Vector3(0f, 1f, 5f));

    // Remote peer (not owner)
    _nviewIsOwner = false;

    var payload = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      VehiclePersistentId = 503,
      LocalPoint = new Vector3(0f, 0.5f, 4f),
      LocalNormal = Vector3.forward,
      MoveInput = new Vector2(1f, 0f),
      IsSprinting = false
    };

    var pkg = new ZPackage();
    pkg.Write(EdgeClimbSyncCore.SerializePayload(in payload));
    pkg.SetPos(0);

    comp.RPC_EdgeClimb_SyncState(999L, pkg);
    Assert.That(comp.IsRemoteSimulating, Is.True);
    Assert.That(CharacterAnimEvent_Patch.m_animatedHumanoids.ContainsKey(animator), Is.True);

    // Step FixedUpdate -> simulates tangent movement and drives remote IK & Animator
    _unity.StepFixedUpdate(0.1f);
    _unity.StepLateUpdate();
    comp.UpdateIK(animator);
    var animState = _phys.GetOrCreateAnimatorState(animator);
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(1f));
    Assert.That(animState.PositionWeights[AvatarIKGoal.RightFoot], Is.EqualTo(1f));
    Assert.That(animState.Bools["inWater"], Is.False);
    Assert.That(animState.Bools["onGround"], Is.True);
    Assert.That(animState.Floats["sideway_speed"], Is.EqualTo(1f).Within(1e-4f));
    // Remote player render transform is pinned directly to the vehicle hull stand-off pose
    Assert.That(player.transform.position.z, Is.EqualTo(4.0f + EdgeClimbConfigSnapshot.CreateDefault().PlayerHullStandOff).Within(0.05f));

    // Late RPC registration retry: if ZNetView was invalid during Awake, FixedUpdate registers once valid
    _nviewValid = false;
    var (_, lateComp, _, _) = CreatePlayer(new Vector3(0f, 1f, 5f));
    Assert.That((bool)EdgeClimbRpcRegisteredField.GetValue(lateComp)!, Is.False);
    _nviewValid = true;
    _unity.StepFixedUpdate(0.02f);
    Assert.That((bool)EdgeClimbRpcRegisteredField.GetValue(lateComp)!, Is.True);
    UnityEngine.Object.DestroyImmediate(lateComp.gameObject);

    // Owner hanging still sends keepalive RPCs from FixedUpdate (even when menu pauses SetControls)
    _nviewIsOwner = true;
    var (ownerPlayer, ownerComp, _, _) = CreatePlayer(new Vector3(0f, 0f, 5.2f));
    Assert.That(ownerComp.TryStartClimbFromInteract(ownerPlayer, vehicle, default), Is.True);
    var rpcCountBeforeKeepalive = RpcInvocations.Count;
    _unity.StepFixedUpdate(1.05f);
    Assert.That(RpcInvocations.Count, Is.GreaterThan(rpcCountBeforeKeepalive));
    ownerComp.StopClimb(callAttachStop: true);
    UnityEngine.Object.DestroyImmediate(ownerComp.gameObject);
    _nviewIsOwner = false;

    // Vaulting RPC transitions remote state
    payload.State = EdgeClimbState.Vaulting;
    var vaultPkg = new ZPackage();
    vaultPkg.Write(EdgeClimbSyncCore.SerializePayload(in payload));
    vaultPkg.SetPos(0);
    comp.RPC_EdgeClimb_SyncState(999L, vaultPkg);
    _unity.StepFixedUpdate(0.15f);
    comp.UpdateIK(animator);
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftFoot], Is.LessThan(1f));

    // Stale timeout stops simulation and zeroes IK weights
    _unity.StepFixedUpdate(3.5f);
    Assert.That(comp.IsRemoteSimulating, Is.False);
    Assert.That(animState.PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(0f));

    // Idle RPC stops simulation immediately
    payload.State = EdgeClimbState.Climbing;
    var startAgainPkg = new ZPackage();
    startAgainPkg.Write(EdgeClimbSyncCore.SerializePayload(in payload));
    startAgainPkg.SetPos(0);
    comp.RPC_EdgeClimb_SyncState(999L, startAgainPkg);
    Assert.That(comp.IsRemoteSimulating, Is.True);

    payload.State = EdgeClimbState.Idle;
    var idlePkg = new ZPackage();
    idlePkg.Write(EdgeClimbSyncCore.SerializePayload(in payload));
    idlePkg.SetPos(0);
    comp.RPC_EdgeClimb_SyncState(999L, idlePkg);
    Assert.That(comp.IsRemoteSimulating, Is.False);
  }

  [Test]
  public void GuardsAndEdgePaths_HoverEligibility_NullRpc_OwnerRpc_IdleIK_BlockDrop_AndOnDisable()
  {
    var (vehicle, hullComp, _) = CreateBoxVehicle(504, Vector3.zero, new Vector3(4f, 4f, 8f));
    var (player, comp, animator, _) = CreatePlayer(new Vector3(0f, 0f, 5.2f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    // CanEvaluateHoverForPlayer guards
    Assert.That(comp.CanEvaluateHoverForPlayer(player, out _), Is.True);
    Assert.That(comp.CanEvaluateHoverForPlayer(null, out _), Is.False);
    _isDedicated = true;
    Assert.That(comp.CanEvaluateHoverForPlayer(player, out _), Is.False);
    _isDedicated = false;
    _isSwimming = false;
    Assert.That(comp.CanEvaluateHoverForPlayer(player, out _), Is.False);
    _isSwimming = true;
    _uiBlocking = true;
    Assert.That(comp.CanEvaluateHoverForPlayer(player, out _), Is.False);
    _uiBlocking = false;
    EdgeClimbConfig.EnableVehicleEdgeClimb.Value = false;
    Assert.That(comp.CanEvaluateHoverForPlayer(player, out _), Is.False);
    EdgeClimbConfig.EnableVehicleEdgeClimb.Value = true;

    // Idle HandleClimbControls & UpdateVault & UpdateIK
    Assert.That(comp.HandleClimbControls(Vector3.forward, false, false, false, false, 0.02f), Is.False);
    comp.UpdateVault(0.02f);
    comp.UpdateIK(null!);
    comp.UpdateIK(animator);
    Assert.That(_phys.GetOrCreateAnimatorState(animator).PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(0f));

    // RPC guards: null pkg, owner ignores own RPC, corrupt bytes, unknown vehicle
    comp.RPC_EdgeClimb_SyncState(1L, null);
    _nviewIsOwner = true;
    var dummyPkg = new ZPackage();
    dummyPkg.Write(new byte[4]);
    dummyPkg.SetPos(0);
    comp.RPC_EdgeClimb_SyncState(1L, dummyPkg);
    _nviewIsOwner = false;
    comp.RPC_EdgeClimb_SyncState(1L, dummyPkg); // corrupt bytes ignored

    var badVehPayload = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      VehiclePersistentId = 999999,
      LocalPoint = Vector3.zero,
      LocalNormal = Vector3.forward
    };
    var badVehPkg = new ZPackage();
    badVehPkg.Write(EdgeClimbSyncCore.SerializePayload(in badVehPayload));
    badVehPkg.SetPos(0);
    comp.RPC_EdgeClimb_SyncState(2L, badVehPkg);
    Assert.That(comp.IsRemoteSimulating, Is.False);

    // Block drop & camera-aligned traversal + excessive hull jump detach
    _nviewIsOwner = true;
    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);
    EdgeClimbConfig.UseCameraAlignedTraversal.Value = true;
    Assert.That(comp.HandleClimbControls(new Vector3(1f, 0f, 0f), false, false, false, false, 0.05f), Is.True);
    Assert.That(comp.HandleClimbControls(Vector3.zero, block: true, false, false, false, 0.02f), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // Excessive hull rebuild jump (> 3m) detaches cleanly
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 0f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 0f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 1f
    }, cfg), Is.True);
    var farGo = new GameObject("FarHull") { layer = LayerHelpers.CustomRaftLayer };
    farGo.transform.SetParent(hullComp.parentTransform, false);
    var farCol = farGo.AddComponent<MeshCollider>();
    _phys.ConfigureMeshCollider(farCol, new Bounds(new Vector3(0f, 0f, 20f), new Vector3(4f, 4f, 4f)), enabled: true, withMesh: true);
    hullComp.convexHullMeshColliders.Clear();
    hullComp.convexHullMeshColliders.Add(farCol);
    hullComp.convexHullMeshColliders.Add(farCol); // count changed (1 -> 2)
    comp.HandleClimbControls(Vector3.zero, false, false, false, false, 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // OnDisable cleans up active climb
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 0f, 18f),
      LocalNormal = Vector3.back,
      WorldPoint = new Vector3(0f, 0f, 18f),
      WorldNormal = Vector3.back,
      Distance = 1f
    }, cfg), Is.True);
    Assert.That(comp.ActiveVehicle, Is.SameAs(vehicle));
    Assert.That(comp.IsOwnedAttachPoint(comp.AttachPoint), Is.True);
    Assert.That(comp.IsOwnedAttachPoint(null), Is.False);
    comp.enabled = false;
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
    _isAttached = false;
    comp.enabled = true;

    // Dedicated server FixedUpdate no-op
    _isDedicated = true;
    _unity.StepFixedUpdate(0.02f);
    _isDedicated = false;
    // Advance past RegrabCooldownSeconds (0.45s) after the prior StopClimb
    _unity.StepUpdate(0.5f);

    // TryStartClimbFromInteract with invalid args, fallback sample, and out-of-range rejection
    Assert.That(comp.TryStartClimbFromInteract(null!, vehicle, default), Is.False);
    Assert.That(comp.TryStartClimb(null!, vehicle, default, cfg), Is.False);
    comp.HandleIncomingDamage(50f); // idle no-op

    var (vEmpty, _, _) = CreateBoxVehicle(506, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    vEmpty.PiecesController.convexHullComponent.convexHullMeshColliders.Clear();
    Assert.That(comp.TryStartClimbFromInteract(player, vEmpty, default), Is.False);
    // Out-of-range fallback sample -> canGrab == false
    Assert.That(comp.TryStartClimbFromInteract(player, vEmpty, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = Vector3.zero,
      LocalNormal = Vector3.forward,
      WorldPoint = Vector3.zero,
      WorldNormal = Vector3.forward,
      Distance = 10f
    }), Is.False);
    // Valid fallback sample -> starts climb even when fresh sample returned empty
    Assert.That(comp.TryStartClimbFromInteract(player, vEmpty, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = Vector3.zero,
      LocalNormal = Vector3.forward,
      WorldPoint = Vector3.zero,
      WorldNormal = Vector3.forward,
      Distance = 1.0f
    }), Is.True);
    // Destroying vehicle mid-climb -> HandleClimbControls detaches cleanly
    typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsDestroying), AnyMember)!.SetValue(vEmpty, true);
    Assert.That(comp.HandleClimbControls(Vector3.forward, false, false, false, false, 0.02f), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // Jump-to-vault at top crest + HandleClimbControls while Vaulting returns true
    var (vVault, _, _) = CreateBoxVehicle(505, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var deckGo = new GameObject("JumpVaultDeck") { layer = LayerHelpers.PieceLayer };
    var deckCol = deckGo.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, dir, results, maxDist, mask, qti) =>
    {
      results[0] = _phys.CreateRaycastHit(deckCol, new Vector3(origin.x, 33.0f, origin.z), Vector3.up, 1.0f);
      return 1;
    };
    Assert.That(comp.TryStartClimb(player, vVault, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 1.7f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 32.7f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 0.5f
    }, cfg), Is.True);
    Assert.That(comp.HandleClimbControls(Vector3.zero, block: false, jump: true, crouch: false, run: false, deltaTime: 0.02f), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Vaulting));
    Assert.That(comp.HandleClimbControls(Vector3.forward, block: false, jump: false, crouch: false, run: false, deltaTime: 0.02f), Is.True);
    // Destroyed/missing hullParent while climbing/vaulting -> UpdateIK zeroes weights & UpdateVault detaches safely
    var savedHull = vVault.PiecesController.convexHullComponent;
    vVault.PiecesController.convexHullComponent = null!;
    comp.UpdateIK(animator);
    Assert.That(_phys.GetOrCreateAnimatorState(animator).PositionWeights[AvatarIKGoal.LeftHand], Is.EqualTo(0f));
    vVault.PiecesController.convexHullComponent = savedHull;
    typeof(VehicleEdgeClimbComponent).GetField("_activeVehicle", AnyMember)!.SetValue(comp, null);
    comp.UpdateVault(0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // Water submersion release while climbing down on mid-hull below waterLevel - 0.6f (31 - 1.7 = 29.3 <= 29.4)
    Assert.That(comp.TryStartClimb(player, vVault, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, -1.7f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 29.3f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 0.5f
    }, cfg), Is.True);
    comp.HandleClimbControls(new Vector3(0f, 0f, -1f), block: false, jump: false, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));

    // OnDisable + OnDestroy clean up remote simulation and hover target
    comp.GetOrCreateHoverTarget();
    _nviewIsOwner = false;
    var remPayload = new EdgeClimbSyncPayload
    {
      State = EdgeClimbState.Climbing,
      VehiclePersistentId = 505,
      LocalPoint = new Vector3(0f, 0f, 4f),
      LocalNormal = Vector3.forward
    };
    comp.ApplyRemoteSyncPayload(remPayload);
    Assert.That(comp.IsRemoteSimulating, Is.True);
    comp.enabled = false;
    Assert.That(comp.IsRemoteSimulating, Is.False);
    comp.enabled = true;
    comp.ApplyRemoteSyncPayload(remPayload);
    UnityEngine.Object.DestroyImmediate(comp.gameObject);
    Assert.That(comp.IsRemoteSimulating, Is.False);
  }

  [Test]
  public void PieceSurfaceMode_HugsPieceFaces_StepsThroughOpenEntrance_AndSyncsKinematicBodyWithoutJitter()
  {
    var (vehicle, _, _) = CreateBoxVehicle(508, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, _, body) = CreatePlayer(new Vector3(0f, 30.5f, 5.2f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    // Configure initial non-kinematic interpolated player body
    body.isKinematic = false;
    body.useGravity = true;
    body.interpolation = RigidbodyInterpolation.Interpolate;
    body.linearVelocity = new Vector3(1f, -2f, 3f);

    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);
    Assert.That(VehicleEdgeClimbComponent.TryGetActivePiecesController(player, out var activePieces), Is.True);
    Assert.That(activePieces, Is.SameAs(vehicle.PiecesController));

    // Kinematic sync engaged cleanly on climb start
    Assert.That(body.isKinematic, Is.True);
    Assert.That(body.useGravity, Is.False);
    Assert.That(body.interpolation, Is.EqualTo(RigidbodyInterpolation.None));

    // FixedUpdate steps kinematic Rigidbody via body.Move (zero Physics.SyncTransforms)
    _rb.ResetCounters();
    _unity.StepFixedUpdate(0.02f);
    Assert.That(_rb.GetOrCreateState(body).MoveCalls, Is.GreaterThanOrEqualTo(1));
    Assert.That(_rb.SyncTransformsCalls, Is.EqualTo(0));

    // Simulate render-frame vehicle interpolation shift -> LateUpdate pins player transform with zero drift
    vehicle.transform.position = new Vector3(2.5f, 31.4f, -1.25f);
    _unity.StepLateUpdate();
    Assert.That(Vector3.Distance(player.transform.position, comp.AttachPoint!.position), Is.LessThan(1e-4f));

    // Holding Shift switches to PieceSurface mode and hugs an onboard piece collider face
    var pieceGo = new GameObject("InnerCabinWall") { layer = LayerHelpers.PieceLayer };
    pieceGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var pieceCol = pieceGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(pieceCol).LocalBounds = new Bounds(new Vector3(0f, 0f, 3.0f), new Vector3(3f, 3f, 0.4f));
    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = pieceCol;
      return 1;
    };
    // Solid wall blocks entrance at first -> player climbs along the piece face!
    _phys.CheckCapsuleOverride = (p0, _, _, _, _) => p0.z < 3.6f;

    comp.HandleClimbControls(new Vector3(1f, 0f, 0f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.1f);
    Assert.That(comp.CurrentSurfaceMode, Is.EqualTo(EdgeClimbSurfaceMode.PieceSurface));
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));

    // Opening appears ahead (entrance clear + interior floor hit) -> pressing Forward vaults smoothly through entrance!
    var interiorDeckCol = new GameObject("CabinFloor") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => false;
    _phys.RaycastNonAllocOverride = (origin, _, results, _, _, _) =>
    {
      results[0] = _phys.CreateRaycastHit(interiorDeckCol, new Vector3(origin.x, 31.4f, origin.z), Vector3.up, 0.9f);
      return 1;
    };

    comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.05f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Vaulting));

    // Complete vault -> restores original non-kinematic body state and registers onboard
    for (var i = 0; i < 20 && comp.CurrentState == EdgeClimbState.Vaulting; i++)
    {
      _unity.StepFixedUpdate(0.02f);
    }

    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
    Assert.That(_addPlayerToLocalShipCalls, Is.EqualTo(1));
    Assert.That(body.isKinematic, Is.False);
    Assert.That(body.useGravity, Is.True);
    Assert.That(body.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));
    Assert.That(VehicleEdgeClimbComponent.TryGetActivePiecesController(player, out _), Is.False);

    // Also verify pressing Jump in PieceSurface mode at an open entrance vaults cleanly inside
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 0f, 3.2f),
      LocalNormal = Vector3.forward,
      WorldPoint = vehicle.transform.TransformPoint(new Vector3(0f, 0f, 3.2f)),
      WorldNormal = Vector3.forward,
      Distance = 0.5f
    }, cfg), Is.True);
    comp.HandleClimbControls(Vector3.zero, block: false, jump: true, crouch: false, run: true, deltaTime: 0.02f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Vaulting));
  }

  [Test]
  public void DefensiveLifecycleAndNullBodyGuards_HandleDedicatedLateUpdateNullBodyAndAutoTopVault()
  {
    var (vehicle, _, _) = CreateBoxVehicle(509, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, _, _) = CreatePlayer(new Vector3(0f, 32.8f, 4.5f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    // Idle kinematic/render sync & remote update are safe no-ops
    comp.SyncLocalKinematicBodyFixedUpdate();
    comp.PinLocalPlayerRenderTransformLateUpdate();
    comp.UpdateRemoteSimulation(0.02f);

    // Dedicated server LateUpdate is a safe no-op
    _isDedicated = true;
    _unity.StepLateUpdate();
    _isDedicated = false;

    // Detached component without a Player ignores RPC safely
    var detachedGo = new GameObject("DetachedEdgeClimb");
    var detachedComp = detachedGo.AddComponent<VehicleEdgeClimbComponent>();
    var dummyPkg = new ZPackage();
    dummyPkg.Write(new byte[4]);
    dummyPkg.SetPos(0);
    detachedComp.RPC_EdgeClimb_SyncState(42L, dummyPkg);
    Assert.That(detachedComp.IsRemoteSimulating, Is.False);

    // Climbing and auto-vaulting upward when player.m_body is null executes cleanly without NRE
    typeof(Character).GetField("m_body", AnyMember)!.SetValue(player, null);
    var deckCol = new GameObject("AutoTopDeck") { layer = LayerHelpers.PieceLayer }.AddComponent<BoxCollider>();
    _phys.RaycastNonAllocOverride = (origin, _, results, _, _, _) =>
    {
      results[0] = _phys.CreateRaycastHit(deckCol, new Vector3(origin.x, 33.0f, origin.z), Vector3.up, 1.0f);
      return 1;
    };
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 1.95f, 4f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 32.95f, 4f),
      WorldNormal = Vector3.forward,
      Distance = 0.5f
    }, cfg), Is.True);

    comp.SyncLocalKinematicBodyFixedUpdate();
    Assert.That(comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: false, deltaTime: 0.05f), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Vaulting));

    comp.StopClimb(callAttachStop: true);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Idle));
  }

  [Test]
  public void ShiftSnapTransition_UpwardSeamStepUp_AntiStuckEscape_AndOverhangInteractFallback()
  {
    var (vehicle, _, _) = CreateBoxVehicle(510, new Vector3(0f, 31f, 0f), new Vector3(4f, 4f, 8f));
    var (player, comp, _, _) = CreatePlayer(new Vector3(0f, 30.5f, 5.2f));
    var cfg = EdgeClimbConfig.CreateSnapshot();

    // 1. Stationary Shift toggle immediately snaps onto recessed piece face, releasing Shift snaps back to convex hull
    var recessedWallGo = new GameObject("RecessedWall") { layer = LayerHelpers.PieceLayer };
    recessedWallGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var recessedWallCol = recessedWallGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(recessedWallCol).LocalBounds = new Bounds(new Vector3(0f, 0f, 3.0f), new Vector3(3f, 3f, 0.4f));
    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = recessedWallCol;
      return 1;
    };

    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);
    Assert.That(comp.AttachPoint!.localPosition.z, Is.GreaterThan(4.1f));

    // Hold Shift while stationary (movedir == zero) -> snaps inward onto recessed piece face (z ~ 3.2 + 0.38 = 3.58)
    comp.HandleClimbControls(Vector3.zero, block: false, jump: false, crouch: false, run: true, deltaTime: 0.02f);
    Assert.That(comp.CurrentSurfaceMode, Is.EqualTo(EdgeClimbSurfaceMode.PieceSurface));
    Assert.That(comp.AttachPoint!.localPosition.z, Is.LessThan(3.8f));

    // Release Shift while stationary -> snaps back out to convex hull (z ~ 4.0 + 0.38 = 4.38)
    comp.HandleClimbControls(Vector3.zero, block: false, jump: false, crouch: false, run: false, deltaTime: 0.02f);
    Assert.That(comp.CurrentSurfaceMode, Is.EqualTo(EdgeClimbSurfaceMode.ConvexHull));
    Assert.That(comp.AttachPoint!.localPosition.z, Is.GreaterThan(4.1f));

    // 2. Upward seam step-up: lower wall ends at local y = 0.0, upper wall starts at local y = 0.15 -> climbing W transitions onto upper wall!
    var lowerWallGo = new GameObject("LowerWall") { layer = LayerHelpers.PieceLayer };
    lowerWallGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var lowerWallCol = lowerWallGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(lowerWallCol).LocalBounds = new Bounds(new Vector3(0f, -1.0f, 3.8f), new Vector3(3f, 2.0f, 0.4f));

    var upperWallGo = new GameObject("UpperWall") { layer = LayerHelpers.PieceLayer };
    upperWallGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var upperWallCol = upperWallGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(upperWallCol).LocalBounds = new Bounds(new Vector3(0f, 1.15f, 3.8f), new Vector3(3f, 2.0f, 0.4f));

    _phys.OverlapSphereNonAllocOverride = (pos, _, results, _, _) =>
    {
      // Lower query near seam hits flat top of lower wall; step-up probe (higher y) hits upper wall
      if (pos.y > 31.25f)
      {
        results[0] = upperWallCol;
        return 1;
      }

      results[0] = lowerWallCol;
      return 1;
    };
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => false;

    comp.StopClimb(callAttachStop: true);
    Assert.That(comp.TryStartClimb(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, -0.02f, 4.0f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 30.98f, 4.0f),
      WorldNormal = Vector3.forward,
      Distance = 0.3f
    }, cfg), Is.True);

    comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: true, deltaTime: 0.05f);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));
    Assert.That(comp.AttachPoint!.localPosition.y, Is.GreaterThan(0.10f));

    // 3. Anti-stuck escape: even if current position is clipped by seabed/trim (CheckCapsule returns true everywhere), player can still climb away!
    _phys.CheckCapsuleOverride = (_, _, _, _, _) => true;
    var yBeforeEscape = comp.AttachPoint!.localPosition.y;
    comp.HandleClimbControls(new Vector3(0f, 0f, 1f), block: false, jump: false, crouch: false, run: false, deltaTime: 0.1f);
    Assert.That(comp.AttachPoint!.localPosition.y, Is.GreaterThan(yBeforeEscape));
    _phys.CheckCapsuleOverride = null;

    // 4. TryStartClimbFromInteract overhang fallback: player above flat top of hull (non-climbable normal) falls back to climbable piece face or fallbackSample
    comp.StopClimb(callAttachStop: true);
    _unity.StepUpdate(0.5f);
    player.transform.position = new Vector3(0f, 32.8f, 3.6f); // chest at (0, 33.8, 3.6) -> nearest hull face is top deck (y=33, upDot=1.0), while recessedWallCol at z=3.0 has vertical +Z face!
    var tallRecessedWallGo = new GameObject("TallRecessedWall") { layer = LayerHelpers.PieceLayer };
    tallRecessedWallGo.transform.SetParent(vehicle.PiecesController.transform, false);
    var tallRecessedWallCol = tallRecessedWallGo.AddComponent<BoxCollider>();
    _phys.GetOrCreateColliderState(tallRecessedWallCol).LocalBounds = new Bounds(new Vector3(0f, 2.5f, 3.0f), new Vector3(3f, 3.0f, 0.4f));
    _phys.OverlapSphereNonAllocOverride = (_, _, results, _, _) =>
    {
      results[0] = tallRecessedWallCol;
      return 1;
    };
    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, default), Is.True);
    Assert.That(comp.CurrentState, Is.EqualTo(EdgeClimbState.Climbing));

    // When no piece face is found either, uses valid climbable fallbackSample
    comp.StopClimb(callAttachStop: true);
    _unity.StepUpdate(0.5f);
    _phys.OverlapSphereNonAllocOverride = (_, _, _, _, _) => 0;
    Assert.That(comp.TryStartClimbFromInteract(player, vehicle, new EdgeClimbSurfaceSample
    {
      IsValid = true,
      LocalPoint = new Vector3(0f, 1.0f, 4.0f),
      LocalNormal = Vector3.forward,
      WorldPoint = new Vector3(0f, 32.0f, 4.0f),
      WorldNormal = Vector3.forward,
      Distance = 1.0f
    }), Is.True);
  }
}
