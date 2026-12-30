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
using DynamicLocations.Structs;
using ValheimVehicles.Controllers;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Controllers;

[TestFixture]
[NonParallelizable]
public class VehicleZSyncTransformTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private UnityUiHarnessModule _uiModule = null!;
  private UnityMathAndHierarchyModule _mathModule = null!;
  private Harmony _harmony = null!;
  private static bool _fakeIsDedicated;
  private string _tempConfigPath = null!;
  private ConfigFile _configFile = null!;
  private ConfigEntry<bool>? _prevSyncAllClients;
  private ConfigEntry<bool>? _prevLeanEntry;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevZoneSystem;
  private readonly List<ZDO> _createdZdos = new();

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZNetIsServerField =
    typeof(ZNet).GetField("m_isServer", AnyMember)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AnyMember)
    ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;
  private static readonly FieldInfo ZoneSystemInstanceField =
    typeof(ZoneSystem).GetField("m_instance", AnyMember)
    ?? typeof(ZoneSystem).GetField("s_instance", AnyMember)!;
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", AnyMember)!;
  private static readonly FieldInfo IsRailField =
    typeof(VehicleManager).GetField("m_isRailVehicle", AnyMember)!;
  private static readonly MethodInfo ClientUpdateAllPiecesMethod =
    typeof(VehiclePiecesController).GetMethod("Client_UpdateAllPieces", AnyMember)!;

  private static bool SkipMethodPrefix() => false;
  private static bool IsDedicatedStub(ref bool __result)
  {
    __result = _fakeIsDedicated;
    return false;
  }

  private static bool PeerIsReadyStub(ZNetPeer __instance, ref bool __result)
  {
    __result = __instance != null && __instance.m_uid != 0L;
    return false;
  }

  private static bool GetGroundHeightStub(Vector3 p, ref float __result)
  {
    __result = 10f;
    return false;
  }

  private static bool IsSleepingStub(Rigidbody __instance, ref bool __result)
  {
    __result = false;
    return false;
  }

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _uiModule = new UnityUiHarnessModule();
    _mathModule = new UnityMathAndHierarchyModule();
    _unity.UseModule(_physics);
    _unity.UseModule(_uiModule);
    _unity.UseModule(_mathModule);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _unity.Registry.FrameCount = 1;
    _unity.Registry.RealtimeSinceStartup = 10f;
    _fakeIsDedicated = false;

    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_zsync_{Guid.NewGuid():N}.cfg");
    _configFile = new ConfigFile(_tempConfigPath, saveOnInit: false);

    _prevSyncAllClients = VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients;
    typeof(VehicleGuiMenuConfig).GetProperty(nameof(VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients))!
      .SetValue(null, _configFile.Bind("Physics", "SyncShipPhysicsOnAllClients", false));

    _prevLeanEntry = PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection;
    typeof(PropulsionConfig).GetProperty(nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection))!
      .SetValue(null, _configFile.Bind("Propulsion", "EXPERIMENTAL_LeanTowardsWindSailDirection", false));

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);
    _prevZoneSystem = ZoneSystemInstanceField.GetValue(null);

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, false);
    typeof(ZNet).GetField("m_peers", AnyMember)?.SetValue(znet, new List<ZNetPeer>());
    ZNetInstanceField.SetValue(null, znet);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    var zoneSystem = (ZoneSystem)FormatterServices.GetUninitializedObject(typeof(ZoneSystem));
    ZoneSystemInstanceField.SetValue(null, zoneSystem);

    _harmony = new Harmony($"com.valheimvehicles.tests.vehiclezsync.{Guid.NewGuid():N}");
    var skip = new HarmonyMethod(typeof(VehicleZSyncTransformTests), nameof(SkipMethodPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZDO), "SetSector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.Sleep)), prefix: skip);
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(VehicleZSyncTransformTests), nameof(IsDedicatedStub)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetPeer), nameof(ZNetPeer.IsReady)),
      prefix: new HarmonyMethod(typeof(VehicleZSyncTransformTests), nameof(PeerIsReadyStub)));
    _harmony.Patch(
      AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.IsSleeping)),
      prefix: new HarmonyMethod(typeof(VehicleZSyncTransformTests), nameof(IsSleepingStub)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZoneSystem), nameof(ZoneSystem.GetGroundHeight), new[] { typeof(Vector3) }),
      prefix: new HarmonyMethod(typeof(VehicleZSyncTransformTests), nameof(GetGroundHeightStub)));

    _createdZdos.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    _harmony?.UnpatchAll(_harmony.Id);
    _fakeIsDedicated = false;
    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore */ }
    }
    _createdZdos.Clear();

    typeof(VehicleGuiMenuConfig).GetProperty(nameof(VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients))!
      .SetValue(null, _prevSyncAllClients);
    typeof(PropulsionConfig).GetProperty(nameof(PropulsionConfig.EXPERIMENTAL_LeanTowardsWindSailDirection))!
      .SetValue(null, _prevLeanEntry);

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZoneSystemInstanceField.SetValue(null, _prevZoneSystem);

    _physics.Reset();
    _unity.Dispose();

    if (File.Exists(_tempConfigPath))
    {
      try { File.Delete(_tempConfigPath); } catch { /* ignore */ }
    }
  }

  private ZDO CreateZdo(ZDOID uid, long ownerId)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    ZdoPositionField.SetValue(zdo, Vector3.zero);
    if (ownerId != 0L) zdo.SetOwner(ownerId);
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject rootGo, VehicleZSyncTransform zsync, Rigidbody syncBody, VehiclePiecesController pieces, Rigidbody localBody, VehicleManager manager, ZDO zdo)
    CreateVehicleRig(ZDOID uid, long ownerId, bool isRailVehicle = false)
  {
    var rootGo = new GameObject("WaterOrLandVehicleRoot");
    var syncBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(rootGo, syncBody);
    syncBody.isKinematic = false;
    syncBody.useGravity = true;
    syncBody.interpolation = RigidbodyInterpolation.Interpolate;
    syncBody.position = Vector3.zero;
    syncBody.rotation = Quaternion.identity;

    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);
    IsRailField.SetValue(manager, isRailVehicle);
    typeof(VehicleManager).GetProperty(nameof(VehicleManager.IsInitialized))!.SetValue(manager, true);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(rootGo, nview);
    var zdo = CreateZdo(uid, ownerId);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, zdo);
    manager.m_nview = nview;

    var piecesGo = new GameObject("PiecesContainer");
    var localBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(piecesGo, localBody);
    localBody.isKinematic = true;
    localBody.useGravity = false;
    localBody.interpolation = RigidbodyInterpolation.Interpolate;
    localBody.position = Vector3.zero;
    localBody.rotation = Quaternion.identity;

    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    pieces.m_nview = nview;
    pieces.m_zdo = zdo;
    pieces.m_syncRigidbody = syncBody;
    pieces.m_localRigidbody = localBody;
    pieces.m_pieces = new List<ZNetView>();
    manager.PiecesController = pieces;

    var zsync = rootGo.AddComponent<VehicleZSyncTransform>();
    zsync.m_syncPosition = true;
    zsync.m_syncRotation = true;
    zsync.m_syncBodyVelocity = true;

    var movement = (VehicleMovementController)FormatterServices.GetUninitializedObject(typeof(VehicleMovementController));
    _unity.Registry.RegisterComponent(rootGo, movement);
    movement.m_body = syncBody;
    movement.zsyncTransform = zsync;
    pieces.MovementController = movement;
    manager.MovementController = movement;

    zsync.TryInit();
    _physics.ResetCounters();
    return (rootGo, zsync, syncBody, pieces, localBody, manager, zdo);
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(60f)]
  public void NonOwnerWaterAndLandVehicle_Jittery10HzOwnerPackets_ZeroBackwardLurchZeroSplitZeroSyncTransforms(float speed)
  {
    // Owner rig (local session 100L owns physics -> dynamic)
    var (_, ownerZsync, ownerBody, _, _, _, ownerZdo) = CreateVehicleRig(new ZDOID(100L, 1u), ownerId: 100L);
    Assert.That(ownerBody.isKinematic, Is.False);

    // Non-owner rig (owned by remote driver 200L -> strictly kinematic buffered Hermite replay)
    var (_, clientZsync, clientBody, clientPieces, clientLocalBody, _, clientZdo) =
      CreateVehicleRig(new ZDOID(200L, 1u), ownerId: 200L);
    Assert.That(clientBody.isKinematic, Is.True, "Non-owner Water/Land vehicle must start strictly kinematic.");
    Assert.That(clientBody.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));

    const float fixedDt = 0.02f;
    var simOwnerTicks = 1000L * TimeSpan.TicksPerSecond;
    ownerZsync.OwnerClockTicksProvider = () => simOwnerTicks;

    int[] packetGaps = { 2, 7, 3, 8, 4, 5 }; // Jittery 40ms..160ms ZDO arrival cadence
    var gapIdx = 0;
    var nextDeliverTick = 1;

    var prevClientX = 0f;
    var reversals = 0;
    var maxSplit = 0f;

    for (var tick = 1; tick <= 150; tick++)
    {
      var t = tick * fixedDt;
      simOwnerTicks += (long)Math.Round(fixedDt * TimeSpan.TicksPerSecond);

      // Owner simulates smooth water/land movement over waves & turns.
      var ownerPos = new Vector3(speed * t, Mathf.Sin(t * 2f) * 0.8f, Mathf.Sin(t * 0.6f) * 1.5f);
      var ownerVel = new Vector3(speed, Mathf.Cos(t * 2f) * 1.6f, Mathf.Cos(t * 0.6f) * 0.9f);
      var ownerRot = RailSplineEvaluator.CreateYawPitchQuaternion(Mathf.Sin(t * 0.6f) * 12f, Mathf.Cos(t * 2f) * 5f);
      ownerBody.position = ownerPos;
      ownerBody.rotation = ownerRot;
      ownerBody.linearVelocity = ownerVel;
      ownerBody.angularVelocity = new Vector3(0f, 0.1f, 0f);
      ownerZsync.transform.hasChanged = true;
      ownerZsync.OwnerSync();

      // Replicate jittery ZDO packet arrival from owner to non-owner peer.
      if (tick == nextDeliverTick)
      {
        clientZdo.SetPosition(ownerZdo.GetPosition());
        clientZdo.SetRotation(ownerZdo.GetRotation());
        clientZdo.Set(ZDOVars.s_velHash, ownerZdo.GetVec3(ZDOVars.s_velHash, Vector3.zero));
        clientZdo.Set(ZDOVars.s_bodyVelHash, ownerZdo.GetVec3(ZDOVars.s_bodyVelHash, Vector3.zero));
        clientZdo.Set(ZDOVars.s_bodyAVelHash, ownerZdo.GetVec3(ZDOVars.s_bodyAVelHash, Vector3.zero));
        clientZdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, ownerZdo.GetLong(VehicleZdoVars.VehicleSyncTimeTicks, 0L));
        clientZdo.DataRevision++;

        nextDeliverTick += packetGaps[gapIdx % packetGaps.Length];
        gapIdx++;
      }

      // Non-owner FixedUpdate: VehicleZSyncTransform.CustomFixedUpdate -> VehiclePiecesController.KinematicSync -> PhysX step
      _unity.Registry.FrameCount++;
      clientZsync.CustomFixedUpdate(fixedDt);
      Assert.That(clientZsync.IsManagingNonOwnerPiecesSync, Is.True);
      clientPieces.KinematicSync();
      _physics.SimulateStep();

      // Non-owner Update mid-interpolation: Client_UpdateAllPieces must NOT call Physics.SyncTransforms() or mutate owner ZDO!
      _physics.ApplyInterpolation(0.45f);
      ClientUpdateAllPiecesMethod.Invoke(clientPieces, null);

      var split = Vector3.Distance(clientBody.position, clientLocalBody.position);
      if (split > maxSplit) maxSplit = split;

      if (tick > 2 && clientBody.position.x < prevClientX - 0.0005f)
      {
        reversals++;
      }
      prevClientX = clientBody.position.x;
    }

    var clientBodyState = _physics.GetOrCreateState(clientBody);
    var clientLocalState = _physics.GetOrCreateState(clientLocalBody);

    Assert.That(reversals, Is.EqualTo(0), $"Non-owner vehicle lurched backward at speed={speed}");
    Assert.That(maxSplit, Is.LessThan(0.0001f), $"Root & pieces split on non-owner at speed={speed}");
    Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0), "Non-owner sync must never call Physics.SyncTransforms().");
    Assert.That(clientBodyState.DirectPositionSetCalls, Is.EqualTo(0), "Non-owner must move via Rigidbody.Move, never direct setter.");
    Assert.That(clientLocalState.DirectPositionSetCalls, Is.EqualTo(0));
    Assert.That(clientBody.position.x, Is.GreaterThan(speed * 2.5f));
  }

  [Test]
  public void OwnershipHandoff_NonOwnerToOwner_PreservesVelocityAndSwitchesToOwnerSyncCleanly()
  {
    var (_, zsync, body, _, _, _, zdo) = CreateVehicleRig(new ZDOID(300L, 1u), ownerId: 200L);
    Assert.That(body.isKinematic, Is.True);

    // Non-owner ingests two moving packets so _clientSyncCore tracks 15 m/s velocity.
    zdo.SetPosition(new Vector3(10f, 0f, 0f));
    zdo.Set(ZDOVars.s_bodyVelHash, new Vector3(15f, 0f, 0f));
    zdo.Set(ZDOVars.s_bodyAVelHash, new Vector3(0f, 0.2f, 0f));
    zdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, 100L * TimeSpan.TicksPerSecond);
    zdo.DataRevision++;
    _unity.Registry.FrameCount++;
    zsync.CustomFixedUpdate(0.02f);

    zdo.SetPosition(new Vector3(11.5f, 0f, 0f));
    zdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, (long)(100.1 * TimeSpan.TicksPerSecond));
    zdo.DataRevision++;
    _unity.Registry.FrameCount++;
    zsync.CustomFixedUpdate(0.02f);
    Assert.That(zsync.IsManagingNonOwnerPiecesSync, Is.True);

    // Ownership transfers to local session (100L), body becomes dynamic, and far-resync triggers cleanly via Move.
    zdo.SetOwner(100L);
    zdo.SetPosition(new Vector3(30f, 0f, 0f));
    zsync.SetKinematic(false);
    Assert.That(body.isKinematic, Is.False);
    zsync.SetGravity(true);
    Assert.That(body.useGravity, Is.True);

    zsync.SyncNow();
    _physics.SimulateStep();

    Assert.That(zsync.IsManagingNonOwnerPiecesSync, Is.False);
    Assert.That(body.linearVelocity.x, Is.EqualTo(15f).Within(0.1f));
    Assert.That(body.position, Is.EqualTo(new Vector3(30f, 0f, 0f)));
    Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0));
  }

  [Test]
  public void RailBypass_DedicatedServerHandoff_NonKinematicOptIn_Scale_OutOfWorld_AndLifecycle()
  {
    // 1. Rail vehicle bypasses VehicleZSyncTransform cleanly on both OwnerSync & ClientSync.
    var (_, railZsync, railBody, _, _, _, _) = CreateVehicleRig(new ZDOID(400L, 1u), ownerId: 100L, isRailVehicle: true);
    railBody.isKinematic = false;
    railZsync.OwnerSync();
    railZsync.ClientSync(0.02f);
    Assert.That(railBody.isKinematic, Is.True);
    Assert.That(railZsync.IsManagingNonOwnerPiecesSync, Is.False);

    // 2. Owner scale sync (uniform & non-uniform) + GetRelativePosition (parented & unparented) + OutOfWorld recovery.
    var (ownerGo, ownerZsync, ownerBody, _, _, _, ownerZdo) = CreateVehicleRig(new ZDOID(401L, 1u), ownerId: 100L);
    ownerZsync.m_syncScale = true;
    ownerGo.transform.localScale = new Vector3(2f, 2f, 2f);
    ownerGo.transform.hasChanged = true;
    ownerZsync.CustomLateUpdate(0.02f);
    Assert.That(ownerZdo.GetFloat(ZDOVars.s_scaleScalarHash, 0f), Is.EqualTo(2f));

    ownerGo.transform.localScale = new Vector3(1f, 2f, 3f);
    ownerGo.transform.hasChanged = true;
    ownerZsync.OwnerSync();
    Assert.That(ownerZdo.GetVec3(ZDOVars.s_scaleHash, Vector3.zero), Is.EqualTo(new Vector3(1f, 2f, 3f)));

    Assert.That(ownerZsync.GetRelativePosition(ownerZdo, out _, out _, out _, out _, out _), Is.False);
    var parentGo = new GameObject("ParentWithNview");
    var parentNview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    var parentZdo = CreateZdo(new ZDOID(402L, 1u), 100L);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(parentNview, parentZdo);
    _unity.Registry.RegisterComponent(parentGo, parentNview);
    var relChildGo = new GameObject("ChildZSync");
    relChildGo.transform.SetParent(parentGo.transform, false);
    var relChildZsync = relChildGo.AddComponent<VehicleZSyncTransform>();
    Assert.That(relChildZsync.GetRelativePosition(ownerZdo, out var relParent, out _, out _, out _, out _), Is.True);
    Assert.That(relParent, Is.EqualTo(parentZdo.m_uid));

    // Out-of-world recovery (y < -5000) moves via Rigidbody.Move cleanly.
    ownerBody.position = new Vector3(0f, -6000f, 0f);
    ownerGo.transform.position = new Vector3(0f, -6000f, 0f);
    ownerZsync.OwnerSync();
    _physics.SimulateStep();
    Assert.That(ownerBody.position.y, Is.EqualTo(11f).Within(0.01f));

    // SetKinematic(true) & SetGravity(false) on owner
    ownerZsync.SetKinematic(true);
    Assert.That(ownerBody.isKinematic, Is.True);
    ownerZsync.SetGravity(true);
    Assert.That(ownerBody.useGravity, Is.False);

    // 3. NonKinematicSync opt-in (SyncShipPhysicsOnAllClients = true) + scale sync + kinematic fallback.
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = true;
    var (nkGo, nkZsync, nkBody, _, _, _, nkZdo) = CreateVehicleRig(new ZDOID(403L, 1u), ownerId: 200L);
    nkZsync.m_syncScale = true;
    nkZsync.SetKinematic(false);
    nkZsync.OwnerSync(); // non-owner bails cleanly
    nkZdo.SetPosition(new Vector3(2f, 0f, 0f));
    nkZdo.SetRotation(RailSplineEvaluator.CreateYawPitchQuaternion(45f, 0f));
    nkZdo.Set(ZDOVars.s_velHash, new Vector3(5f, 0f, 0f));
    nkZdo.Set(ZDOVars.s_bodyVelHash, new Vector3(5f, 0f, 0f));
    nkZdo.Set(ZDOVars.s_scaleHash, new Vector3(2f, 3f, 2f));
    nkZdo.DataRevision++;

    _unity.Registry.FrameCount++;
    nkZsync.ClientSync(0.02f);
    _physics.SimulateStep();
    Assert.That(nkBody.position.x, Is.GreaterThan(0f));
    Assert.That(nkGo.transform.localScale, Is.EqualTo(new Vector3(2f, 3f, 2f)));

    // Scalar scale + zero body velocity Sleep path + SyncPosition early-return when already at target
    nkZdo.Set(ZDOVars.s_scaleHash, Vector3.zero);
    nkZdo.Set(ZDOVars.s_scaleScalarHash, 1.5f);
    nkZdo.Set(ZDOVars.s_bodyVelHash, Vector3.zero);
    nkZdo.Set(ZDOVars.s_bodyAVelHash, Vector3.zero);
    nkZdo.Set(ZDOVars.s_velHash, Vector3.zero);
    nkZdo.SetPosition(nkGo.transform.position);
    _unity.Registry.FrameCount++;
    nkZsync.ClientSync(0.02f);
    Assert.That(nkGo.transform.localScale, Is.EqualTo(new Vector3(1.5f, 1.5f, 1.5f)));

    // NonKinematicSync with SyncShipPhysicsOnAllClients=true while body is kinematic routes to KinematicClientSync;
    // direct NonKinematicSync call while kinematic bails safely.
    nkBody.isKinematic = true;
    nkZsync.NonKinematicSync(nkZdo, 0.02f);
    nkZsync.ClientSync(0.02f);
    nkZsync.CustomUpdate(0.02f, 1f);
    nkZsync.OnDisable();
    Assert.That(nkZsync.IsManagingNonOwnerPiecesSync, Is.False);

    // 4. Dedicated server stays kinematic, skips non-owner, handles empty/ineligible peers, cooldown, and hands off to eligible peer.
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = false;
    var znet = (ZNet)ZNetInstanceField.GetValue(null)!;
    _fakeIsDedicated = true;
    ZNetIsServerField.SetValue(ZNetIsServerField.IsStatic ? null : znet, true);
    var peers = (List<ZNetPeer>)typeof(ZNet).GetField("m_peers", AnyMember)!.GetValue(znet)!;

    // Non-owner on dedicated server returns early cleanly
    var (_, dedNonOwnerZsync, _, _, _, _, _) = CreateVehicleRig(new ZDOID(405L, 1u), ownerId: 777L);
    dedNonOwnerZsync.OwnerSync();

    // Owner on dedicated server with no peers yet (syncs transform + skips handoff)
    var (_, dedZsync, dedBody, _, _, _, dedZdo) = CreateVehicleRig(new ZDOID(404L, 1u), ownerId: 100L);
    dedZdo.SetPosition(new Vector3(3f, 0f, 0f));
    dedZdo.SetRotation(RailSplineEvaluator.CreateYawPitchQuaternion(30f, 0f));
    dedZsync.SetKinematic(false);
    dedZsync.SetGravity(true);
    Assert.That(dedBody.isKinematic, Is.True);
    Assert.That(dedBody.useGravity, Is.False);
    dedZsync.OwnerSync(); // peers.Count == 0
    dedZsync.OwnerSync(); // cooldown blocks immediate retry

    // Add out-of-range peer (selectedPeerUid == 0) + eligible peer after cooldown
    _unity.Registry.RealtimeSinceStartup = 15f;
    var farPeer = (ZNetPeer)FormatterServices.GetUninitializedObject(typeof(ZNetPeer));
    farPeer.m_uid = 888L;
    farPeer.m_refPos = new Vector3(5000f, 0f, 5000f);
    peers.Add(farPeer);
    dedZsync.OwnerSync();
    Assert.That(dedZdo.GetOwner(), Is.EqualTo(100L));

    _unity.Registry.RealtimeSinceStartup = 20f;
    var peer = (ZNetPeer)FormatterServices.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = 777L;
    peer.m_refPos = Vector3.zero;
    typeof(ZNetPeer).GetField("m_characterID", AnyMember)?.SetValue(peer, new ZDOID(777L, 1u));
    peers.Add(peer);
    dedZsync.OwnerSync();
    Assert.That(dedZdo.GetOwner(), Is.EqualTo(777L), "Dedicated server must hand off ownership to eligible nearby peer.");
  }

  [Test]
  public void MultiFixedUpdateSameRenderFrame_AndOwnerRevisionOnlyUpdates_StepSmoothlyWithoutFreeze()
  {
    var (_, clientZsync, clientBody, _, _, _, clientZdo) =
      CreateVehicleRig(new ZDOID(500L, 1u), ownerId: 200L);

    // Seed snapshots at t=10.0s, 10.1s, 10.2s and warm past the 120ms interpolation cushion.
    for (var i = 0; i < 3; i++)
    {
      clientZdo.SetPosition(new Vector3(i * 2f, 0f, 0f));
      clientZdo.Set(ZDOVars.s_bodyVelHash, new Vector3(20f, 0f, 0f));
      clientZdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, (long)((10.0 + i * 0.1) * TimeSpan.TicksPerSecond));
      clientZdo.DataRevision++;
      for (var tick = 0; tick < 5; tick++)
      {
        _unity.Registry.FrameCount++;
        clientZsync.CustomFixedUpdate(0.02f);
        _physics.SimulateStep();
      }
    }

    var snapshotsBeforeOwnerRev = clientZsync.ClientSyncCore.SnapshotCount;

    // OwnerRevision-only bump (without DataRevision change) at t=10.3s, pos=6m
    clientZdo.SetPosition(new Vector3(6f, 0f, 0f));
    clientZdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, (long)(10.3 * TimeSpan.TicksPerSecond));
    var savedDataRev = clientZdo.DataRevision;
    clientZdo.DataRevision = savedDataRev;
    clientZdo.OwnerRevision++;

    // Execute TWO FixedUpdate ticks within the SAME render frame (FrameCount = 500, simulating <50 FPS client).
    _unity.Registry.FrameCount = 500;
    clientZsync.CustomFixedUpdate(0.02f);
    _physics.SimulateStep();
    var posAfterTick1 = clientBody.position;

    clientZsync.CustomFixedUpdate(0.02f);
    _physics.SimulateStep();
    var posAfterTick2 = clientBody.position;

    Assert.That(posAfterTick2.x, Is.GreaterThan(posAfterTick1.x + 0.1f),
      "Second FixedUpdate in the same render frame must still advance smoothly instead of freezing.");
    Assert.That(clientZsync.ClientSyncCore.SnapshotCount, Is.EqualTo(snapshotsBeforeOwnerRev + 1),
      "OwnerRevision-only ZDO update must still ingest a new snapshot.");
  }

  [Test]
  public void TryInitGuards_FallbackHelpers_NonKinematicSnap_AndPreferredPeerDedicatedHandoff()
  {
    // 1. TryInit returns false when ZNetView / Rigidbody are missing; OnEnable registers instance; GetVelocity/GetPosition fallback without body.
    var bareGo = new GameObject("BareZSync");
    var bareZsync = bareGo.AddComponent<VehicleZSyncTransform>();
    Assert.That(bareZsync.TryInit(), Is.False);
    bareZsync.OwnerSync();
    bareZsync.ClientSync(0.02f);
    bareZsync.CustomFixedUpdate(0.02f);
    bareZsync.CustomLateUpdate(0.02f);
    bareZsync.SetKinematic(true);
    bareZsync.SetGravity(true);
    Assert.That(bareZsync.GetVelocity(), Is.EqualTo(Vector3.zero));
    bareGo.transform.position = new Vector3(4f, 5f, 6f);
    Assert.That(bareZsync.GetPosition(), Is.EqualTo(new Vector3(4f, 5f, 6f)));
    bareZsync.OnEnable();
    bareZsync.OnDisable();

    // 2. Rail prefab hash fallback when VehicleManager is absent.
    var railFallbackGo = new GameObject("RailFallbackNoManager");
    var railFallbackBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(railFallbackGo, railFallbackBody);
    var railFallbackNview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    var railFallbackZdo = CreateZdo(new ZDOID(600L, 1u), 100L);
    railFallbackZdo.SetPrefab(IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle));
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(railFallbackNview, railFallbackZdo);
    _unity.Registry.RegisterComponent(railFallbackGo, railFallbackNview);
    var railFallbackZsync = railFallbackGo.AddComponent<VehicleZSyncTransform>();
    Assert.That(railFallbackZsync.TryInit(), Is.True);
    Assert.That(railFallbackBody.isKinematic, Is.True);
    railFallbackZsync.OwnerSync();
    railFallbackZsync.ClientSync(0.02f);

    // 3. NonKinematicSync far teleport snap (>= 25m) + !m_syncBodyVelocity Sleep branch.
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = true;
    var (_, nkZsync, nkBody, _, _, _, nkZdo) = CreateVehicleRig(new ZDOID(601L, 1u), ownerId: 200L);
    nkZsync.m_syncBodyVelocity = false;
    nkZdo.SetPosition(new Vector3(100f, 0f, 0f));
    nkZdo.DataRevision++;
    nkZsync.ClientSync(0.02f);
    _physics.SimulateStep();
    Assert.That(nkBody.position.x, Is.EqualTo(100f).Within(0.1f));

    // 4. KinematicClientSync with m_syncScale = true and partial sync flags + immediate ownership handoff inside ClientSync.
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = false;
    var (kGo, kZsync, kBody, _, _, _, kZdo) = CreateVehicleRig(new ZDOID(602L, 1u), ownerId: 200L);
    kZsync.m_syncScale = true;
    kZdo.SetPosition(new Vector3(5f, 0f, 0f));
    kZdo.Set(ZDOVars.s_bodyVelHash, new Vector3(10f, 0f, 0f));
    kZdo.Set(ZDOVars.s_scaleScalarHash, 2.5f);
    kZdo.Set(VehicleZdoVars.VehicleSyncTimeTicks, 50L * TimeSpan.TicksPerSecond);
    kZdo.DataRevision++;
    kZsync.ClientSync(0.02f);
    Assert.That(kGo.transform.localScale, Is.EqualTo(new Vector3(2.5f, 2.5f, 2.5f)));

    // Ownership transfers while ClientSync runs first (before OwnerSync).
    kZdo.SetOwner(100L);
    kZsync.SetKinematic(false);
    kZsync.ClientSync(0.02f);
    Assert.That(kZsync.IsManagingNonOwnerPiecesSync, Is.False);
    Assert.That(kBody.linearVelocity.x, Is.EqualTo(10f).Within(0.1f));

    // 5. Ownership handoff with empty _clientSyncCore falls back to ZDO velocity, plus invalid-nview guards.
    var (_, freshZsync, freshBody, _, _, _, freshZdo) = CreateVehicleRig(new ZDOID(603L, 1u), ownerId: 200L);
    freshZdo.Set(ZDOVars.s_bodyVelHash, new Vector3(7f, 0f, 0f));
    freshZdo.Set(ZDOVars.s_bodyAVelHash, new Vector3(0f, 0.3f, 0f));
    freshZdo.SetOwner(100L);
    freshZsync.SetKinematic(false);
    freshZsync.OwnerSync();
    Assert.That(freshBody.linearVelocity.x, Is.EqualTo(7f).Within(0.01f));

    // Null ZDO / invalid ZNetView guards on CustomFixedUpdate, CustomLateUpdate, SyncNow, ClientSync, OwnerSync
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(freshZsync.m_nview, null);
    freshZsync.CustomFixedUpdate(0.02f);
    freshZsync.CustomLateUpdate(0.02f);
    freshZsync.SyncNow();
    freshZsync.ClientSync(0.02f);
    freshZsync.OwnerSync();
  }

  [Test]
  public void OwnerSync_WhenStationDocked_WritesAuthoritativeDockPoseAndZeroVelocityToZdo()
  {
    var (go, zsync, body, _, _, vm, zdo) = CreateVehicleRig(new ZDOID(701L, 1u), ownerId: 100L);
    var dockPos = new Vector3(42f, 3.5f, -18f);
    var dockRot = Quaternion.Euler(0f, 90f, 0f);

    // Seed drifted ZDO + cached pose + non-zero cached velocity
    zdo.SetPosition(new Vector3(1f, 0f, 1f));
    zdo.SetRotation(Quaternion.Euler(0f, 15f, 0f));
    zsync.m_positionCached = new Vector3(1f, 0f, 1f);
    zsync.m_velocityCached = new Vector3(3f, 0f, 0f);
    body.position = new Vector3(41f, 3f, -17f);
    body.rotation = Quaternion.Euler(5f, 80f, 0f);

    // Seed station-docked state on VehicleDockController
    var dockCtrl = vm.GetOrAddDockController();
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, global::ValheimVehicles.SharedScripts.Docking.StationDockPhase.Docked);
    typeof(VehicleDockController).GetField("_activeTargetKind", AnyMember)!.SetValue(dockCtrl, global::ValheimVehicles.SharedScripts.Docking.StationDockTargetKind.Station);
    typeof(VehicleDockController).GetField("_dockedStationId", AnyMember)!.SetValue(dockCtrl, "st_zsync");
    typeof(VehicleDockController).GetField("_targetPosition", AnyMember)!.SetValue(dockCtrl, dockPos);
    typeof(VehicleDockController).GetField("_targetRotation", AnyMember)!.SetValue(dockCtrl, dockRot);

    zsync.OwnerSync();

    Assert.That(Vector3.Distance(zdo.GetPosition(), dockPos), Is.LessThan(0.001f));
    Assert.That(Quaternion.Angle(zdo.GetRotation(), dockRot), Is.LessThan(0.05f));
    Assert.That(zdo.GetVec3(ZDOVars.s_velHash, Vector3.one), Is.EqualTo(Vector3.zero));
    Assert.That(zsync.m_positionCached, Is.EqualTo(dockPos));
    Assert.That(zsync.m_velocityCached, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ClientSync_WhenStationDocked_HoldsAuthoritativeDockPose_And_ResetsClientSyncCore()
  {
    var (_, zsync, body, _, piecesBody, vm, zdo) = CreateVehicleRig(new ZDOID(702L, 1u), ownerId: 200L);
    var dockPos = new Vector3(50f, 4f, -20f);
    var dockRot = Quaternion.Euler(0f, 180f, 0f);

    // Seed stale Hermite buffer state as if the vehicle was moving before docking
    zsync.ClientSyncCore.IngestSnapshot(1000L, new Vector3(45f, 4f, -20f), Quaternion.identity, new Vector3(5f, 0f, 0f), Vector3.zero);
    Assert.That(zsync.ClientSyncCore.SnapshotCount, Is.EqualTo(1));

    // Drift body and piecesBody slightly and seed a different ZDO position
    body.position = new Vector3(50f, 4.15f, -20f);
    piecesBody.position = new Vector3(50f, 4.15f, -20f);
    zdo.SetPosition(new Vector3(49f, 4.5f, -20f));
    zdo.DataRevision++;

    var dockCtrl = vm.GetOrAddDockController();
    typeof(VehicleDockController).GetField("_currentPhase", AnyMember)!.SetValue(dockCtrl, global::ValheimVehicles.SharedScripts.Docking.StationDockPhase.Docked);
    typeof(VehicleDockController).GetField("_activeTargetKind", AnyMember)!.SetValue(dockCtrl, global::ValheimVehicles.SharedScripts.Docking.StationDockTargetKind.Station);
    typeof(VehicleDockController).GetField("_dockedStationId", AnyMember)!.SetValue(dockCtrl, "st_nonowner_lock");
    typeof(VehicleDockController).GetField("_targetPosition", AnyMember)!.SetValue(dockCtrl, dockPos);
    typeof(VehicleDockController).GetField("_targetRotation", AnyMember)!.SetValue(dockCtrl, dockRot);

    zsync.ClientSync(0.02f);

    Assert.That(body.isKinematic, Is.True);
    Assert.That(zsync.IsManagingNonOwnerPiecesSync, Is.True);
    Assert.That(zsync.ClientSyncCore.SnapshotCount, Is.EqualTo(0));
    Assert.That(Vector3.Distance(body.position, dockPos), Is.LessThan(0.001f));
    Assert.That(Vector3.Distance(piecesBody.position, dockPos), Is.LessThan(0.001f));
    Assert.That(Quaternion.Angle(body.rotation, dockRot), Is.LessThan(0.05f));
    Assert.That(Quaternion.Angle(piecesBody.rotation, dockRot), Is.LessThan(0.05f));
  }

  [Test]
  public void ClientSync_WhenSyncAllClientsTrueAndBodyKinematic_SetsIsManagingNonOwnerPiecesSync()
  {
    VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = true;
    try
    {
      var (_, zsync, body, _, _, _, zdo) = CreateVehicleRig(new ZDOID(703L, 1u), ownerId: 200L);
      body.isKinematic = true;
      zdo.SetPosition(new Vector3(10f, 1f, 10f));
      zdo.DataRevision++;

      zsync.ClientSync(0.02f);

      Assert.That(zsync.IsManagingNonOwnerPiecesSync, Is.True);
    }
    finally
    {
      VehicleGuiMenuConfig.SyncShipPhysicsOnAllClients.Value = false;
    }
  }
}
