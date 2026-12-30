using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Patches;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts.RailSystem;
using ValheimVehicles.Tests.RailSystem;

namespace ValheimVehicles.Tests.Patches;

[TestFixture]
[NonParallelizable]
public class ZSyncTransformVehiclePatchesTests
{
  private const BindingFlags AnyMember =
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _physics = null!;
  private Harmony _harmony = null!;

  private object? _prevZNet;
  private object? _prevZNetScene;
  private object? _prevZdoMan;
  private readonly List<ZDO> _createdZdos = new();
  private static readonly Dictionary<ZDOID, GameObject> NetSceneInstances = new();

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", AnyMember)!;

  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", AnyMember)
    ?? typeof(ZNetScene).GetField("m_instance", AnyMember)!;

  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", AnyMember)
    ?? typeof(ZDOMan).GetField("m_instance", AnyMember)!;

  private static bool FindInstanceStub(ZDOID id, ref GameObject? __result)
  {
    NetSceneInstances.TryGetValue(id, out __result);
    return false;
  }

  private static bool SkipMethodPrefix() => false;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _physics = new RigidbodyHarnessModule();
    _unity.UseModule(_physics);
    _unity.Registry.FixedDeltaTime = 0.02f;
    _unity.Registry.DeltaTime = 1f / 150f;
    _unity.Registry.FrameCount = 1;

    ZSyncTransform_VehiclePatches.ResetAll();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    NetSceneInstances.Clear();
    _createdZdos.Clear();

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = ZdoManInstanceField.GetValue(null);

    var znet = (ZNet)FormatterServices.GetUninitializedObject(typeof(ZNet));
    ZNetInstanceField.SetValue(null, znet);

    var netScene = (ZNetScene)FormatterServices.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, netScene);

    var zdoMan = (ZDOMan)FormatterServices.GetUninitializedObject(typeof(ZDOMan));
    typeof(ZDOMan).GetField("m_sessionID", AnyMember)?.SetValue(zdoMan, 100L);
    typeof(ZDOMan).GetField("m_clientChangeQueue", AnyMember)?.SetValue(zdoMan, new HashSet<ZDOID>());
    typeof(ZDOMan).GetField("m_objectsByID", AnyMember)?.SetValue(zdoMan, new Dictionary<ZDOID, ZDO>());
    ZdoManInstanceField.SetValue(null, zdoMan);

    _harmony = new Harmony($"com.valheimvehicles.tests.zsynctransform.{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.FindInstance), new[] { typeof(ZDOID) }),
      prefix: new HarmonyMethod(typeof(ZSyncTransformVehiclePatchesTests), nameof(FindInstanceStub)));
    var skip = new HarmonyMethod(typeof(ZSyncTransformVehiclePatchesTests), nameof(SkipMethodPrefix));
    _harmony.Patch(AccessTools.Method(typeof(ZDOMan), "SetDirtySector"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Character), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Humanoid), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(Player), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZNetView), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(ZSyncTransform), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleManager), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "Awake"), prefix: skip);
    _harmony.Patch(AccessTools.Method(typeof(VehicleOnboardController), "OnEnable"), prefix: skip);
  }

  [TearDown]
  public void TearDown()
  {
    ZSyncTransform_VehiclePatches.ResetAll();
    VehicleOnboardController.CharacterOnboardDataItems.Clear();
    NetSceneInstances.Clear();
    _harmony.UnpatchAll(_harmony.Id);

    foreach (var zdo in _createdZdos)
    {
      try { ZDOExtraData.Release(zdo, zdo.m_uid); } catch { /* ignore cleanup errors */ }
    }
    _createdZdos.Clear();

    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);

    _physics.Reset();
    _unity.Dispose();
  }

  private ZDO CreateZdo(ZDOID uid, long ownerId)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = uid;
    if (ownerId != 0L)
    {
      zdo.SetOwner(ownerId);
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject rootGo, VehicleManager manager, GameObject piecesGo, VehiclePiecesController pieces, Rigidbody localBody, VehicleOnboardController onboard, ZDO vehicleZdo)
    CreateVehicleRig(ZDOID vehicleUid)
  {
    // Real ValheimVehicles hierarchy: ZNetView lives on VehicleManager root, NOT on VehiclePiecesContainer!
    var rootGo = new GameObject("ValheimVehicles_Root");
    var manager = (VehicleManager)FormatterServices.GetUninitializedObject(typeof(VehicleManager));
    _unity.Registry.RegisterComponent(rootGo, manager);

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(rootGo, nview);
    var vehicleZdo = CreateZdo(vehicleUid, ownerId: 100L);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, vehicleZdo);
    manager.m_nview = nview;

    var piecesGo = new GameObject("ValheimVehicles_PiecesContainer");
    var localBody = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(piecesGo, localBody);
    localBody.isKinematic = true;
    localBody.interpolation = RigidbodyInterpolation.Interpolate;
    localBody.position = Vector3.zero;
    localBody.rotation = Quaternion.identity;

    var pieces = (VehiclePiecesController)FormatterServices.GetUninitializedObject(typeof(VehiclePiecesController));
    _unity.Registry.RegisterComponent(piecesGo, pieces);
    pieces.Manager = manager;
    pieces.m_localRigidbody = localBody;

    var onboard = (VehicleOnboardController)FormatterServices.GetUninitializedObject(typeof(VehicleOnboardController));
    _unity.Registry.RegisterComponent(piecesGo, onboard);
    onboard.PiecesController = pieces;
    onboard.Manager = manager;

    manager.PiecesController = pieces;
    manager.OnboardController = onboard;
    pieces.OnboardController = onboard;

    NetSceneInstances[vehicleUid] = rootGo;
    _physics.ResetCounters();
    return (rootGo, manager, piecesGo, pieces, localBody, onboard, vehicleZdo);
  }

  private (GameObject go, Player player, ZSyncTransform sync, Rigidbody body, ZNetView nview, ZDO zdo)
    CreateCharacterRig(string name, ZDOID uid, long ownerId, bool isPlayer = true)
  {
    var go = new GameObject(name);
    var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(go, player);

    var body = (Rigidbody)FormatterServices.GetUninitializedObject(typeof(Rigidbody));
    _unity.Registry.RegisterComponent(go, body);
    body.isKinematic = false;
    body.useGravity = true;
    body.interpolation = RigidbodyInterpolation.Interpolate;

    var nview = (ZNetView)FormatterServices.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(go, nview);
    var zdo = CreateZdo(uid, ownerId);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, zdo);
    typeof(Character).GetField("m_nview", AnyMember)!.SetValue(player, nview);
    typeof(Character).GetField("m_body", AnyMember)!.SetValue(player, body);

    var sync = (ZSyncTransform)FormatterServices.GetUninitializedObject(typeof(ZSyncTransform));
    _unity.Registry.RegisterComponent(go, sync);
    sync.m_syncPosition = true;
    sync.m_syncRotation = true;
    sync.m_syncScale = false;
    sync.m_characterParentSync = true;
    typeof(ZSyncTransform).GetField("m_nview", AnyMember)!.SetValue(sync, nview);
    typeof(ZSyncTransform).GetField("m_body", AnyMember)!.SetValue(sync, body);
    typeof(ZSyncTransform).GetField("m_character", AnyMember)!.SetValue(sync, player);
    typeof(ZSyncTransform).GetField("m_lastUpdateFrame", AnyMember)!.SetValue(sync, -1);

    NetSceneInstances[uid] = go;
    return (go, player, sync, body, nview, zdo);
  }

  [TestCase(1f)]
  [TestCase(12f)]
  [TestCase(24f)]
  [TestCase(35f)]
  [TestCase(60f)]
  public void PlayerLookingAtAnotherPlayer_OnMovingAndTurningVehicle_ZeroVisualJitterAcrossSpeedsAnd150Fps(float vehicleSpeed)
  {
    var vehicleUid = new ZDOID(10L, 1u);
    var (_, _, piecesGo, _, localBody, onboard, _) = CreateVehicleRig(vehicleUid);

    // Player A (local observer standing on deck at local (-2, 1, 0))
    var (playerAGo, _, _, playerABody, _, _) = CreateCharacterRig("PlayerA_Observer", new ZDOID(100L, 1u), ownerId: 100L);
    playerABody.interpolation = RigidbodyInterpolation.None;
    playerAGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    playerAGo.transform.localPosition = new Vector3(-2f, 1f, 0f);
    playerAGo.transform.localRotation = Quaternion.identity;

    // Player B (owner simulation on Player B's client — standing on deck at local (+3, 1, +2))
    var playerBUid = new ZDOID(200L, 2u);
    var (ownerBGo, ownerBPlayer, ownerBSync, _, _, ownerBZdo) = CreateCharacterRig("PlayerB_Owner", playerBUid, ownerId: 100L);
    var playerBLocalOffset = new Vector3(3f, 1f, 2f);
    var playerBLocalRot = RailSplineEvaluator.CreateYawPitchQuaternion(180f, 0f);
    VehicleOnboardController.CharacterOnboardDataItems[playerBUid] = new WaterZoneCharacterData(ownerBPlayer, onboard);

    // Player B's remote representation on Player A's observer client (ownerId != 100L -> !IsOwner()),
    // starting already standing on the deck at playerBLocalOffset.
    var remoteBUid = new ZDOID(200L, 20u);
    var (remoteBGo, _, remoteBSync, remoteBBody, _, remoteBZdo) = CreateCharacterRig("PlayerB_RemoteOnA", remoteBUid, ownerId: 200L);
    remoteBGo.transform.position = playerBLocalOffset;
    remoteBGo.transform.rotation = playerBLocalRot;

    var expectedRelativeDeckVector = playerBLocalOffset - playerAGo.transform.localPosition;
    var maxRelativeVisualError = 0f;
    var vehiclePos = Vector3.zero;
    var vehicleYaw = 0f;
    const float fixedDt = 0.02f;
    const int renderFramesPerPhysicsTick = 3; // 150 FPS vs 50 Hz FixedUpdate

    // Simulate 100 physics ticks (2 seconds) = 300 render frames with realistic 10 Hz ZDO packets (every 5 physics ticks).
    for (var tick = 1; tick <= 100; tick++)
    {
      vehicleYaw += 20f * fixedDt;
      var vehicleRot = RailSplineEvaluator.CreateYawPitchQuaternion(vehicleYaw, 0f);
      vehiclePos += vehicleRot * Vector3.forward * (vehicleSpeed * fixedDt);

      // Move vehicle kinematically (exactly like RailCarMovementDriver / VehiclePiecesController)
      localBody.Move(vehiclePos, vehicleRot);
      _physics.SimulateStep();

      // Update owner Player B's world pose on deck (Player B is standing still relative to deck)
      ownerBGo.transform.position = piecesGo.transform.TransformPoint(playerBLocalOffset);
      ownerBGo.transform.rotation = piecesGo.transform.rotation * playerBLocalRot;

      // Owner encodes relative position every 5 ticks (~10 Hz Valheim ZDO send cadence)
      if (tick == 1 || tick % 5 == 0)
      {
        _unity.Registry.DeltaTime = fixedDt * 5f;
        var parentId = ZDOID.None;
        var joint = string.Empty;
        var relPos = Vector3.zero;
        var relRot = Quaternion.identity;
        var relVel = Vector3.zero;
        var relResult = false;

        var runVanillaOwner = ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(
          ownerBSync, ownerBZdo, ref parentId, ref joint, ref relPos, ref relRot, ref relVel, ref relResult);

        Assert.That(runVanillaOwner, Is.False, "Owner standing on VehiclePiecesContainer must use vehicle-local sync.");
        Assert.That(relResult, Is.True);
        Assert.That(parentId, Is.EqualTo(vehicleUid));
        Assert.That(Vector3.Distance(relPos, playerBLocalOffset), Is.LessThan(0.001f));
        Assert.That(relVel.magnitude, Is.LessThan(0.001f), "Standing player must report zero deck-local velocity even at 60 m/s.");

        // Deliver ZDO packet to Player A's observer client
        remoteBZdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, parentId);
        remoteBZdo.Set(ZDOVars.s_attachJointHash, joint);
        remoteBZdo.Set(ZDOVars.s_relPosHash, relPos);
        remoteBZdo.Set(ZDOVars.s_relRotHash, relRot);
        remoteBZdo.Set(ZDOVars.s_velHash, relVel);
        remoteBZdo.DataRevision++;
      }

      // Observer ClientSync runs in FixedUpdate -> returns false (skips vanilla world-space lerp & Physics.SyncTransforms)
      _unity.Registry.FrameCount++;
      var runVanillaClient = ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteBSync, fixedDt);
      Assert.That(runVanillaClient, Is.False);
      ZSyncTransform_VehiclePatches.MonoUpdaters_FixedUpdate_Postfix();
      _physics.SimulateStep();

      // 3 render frames per physics tick at alpha = 0.0, 0.33, 0.66 (150 FPS)
      for (var r = 0; r < renderFramesPerPhysicsTick; r++)
      {
        var alpha = r / (float)renderFramesPerPhysicsTick;
        _physics.ApplyInterpolation(alpha);
        _unity.Registry.DeltaTime = fixedDt / renderFramesPerPhysicsTick;

        ZSyncTransform_VehiclePatches.MonoUpdaters_Update_Postfix();
        ZSyncTransform_VehiclePatches.MonoUpdaters_LateUpdate_Postfix();

        // Measure visual vector from Player A to Player B in deck frame at every sub-frame alpha (150 FPS).
        // After the brief initial boarding blend (tick >= 25 = 0.5s), steady-state visual error must be ~0.0000m
        // across ALL sub-frame alphas (0.0, 0.33, 0.66) at speeds 1..60 m/s.
        if (tick >= 25)
        {
          var playerAWorld = playerAGo.transform.position;
          var playerBWorld = remoteBGo.transform.position;
          var observedRelativeInDeckFrame =
            CharacterVehicleSyncCore.InvertQuaternion(piecesGo.transform.rotation) * (playerBWorld - playerAWorld);
          var err = Vector3.Distance(observedRelativeInDeckFrame, expectedRelativeDeckVector);
          if (err > maxRelativeVisualError) maxRelativeVisualError = err;
        }
      }
    }

    var remoteBodyState = _physics.GetOrCreateState(remoteBBody);
    Assert.That(remoteBGo.transform.parent == piecesGo.transform, Is.True);
    Assert.That(maxRelativeVisualError, Is.LessThan(0.001f),
      $"Expected zero visual sawtooth jitter between Player A and Player B at speed={vehicleSpeed} m/s");
    Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0),
      "Remote character sync must never call global Physics.SyncTransforms().");
    Assert.That(remoteBodyState.DirectPositionSetCalls, Is.EqualTo(0),
      "Remote character Rigidbody must move via Rigidbody.Move, never direct position setter.");
    Assert.That(remoteBodyState.MoveCalls, Is.EqualTo(100));
  }

  [Test]
  public void RemotePlayerWalkingOnMovingDeck_SmoothLocalMotionWithoutOvershootOrSnaps()
  {
    var vehicleUid = new ZDOID(11L, 1u);
    var (_, _, piecesGo, _, localBody, _, _) = CreateVehicleRig(vehicleUid);
    var (_, _, remoteBSync, _, _, remoteBZdo) = CreateCharacterRig("Walker_Remote", new ZDOID(201L, 1u), ownerId: 201L);

    remoteBZdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, vehicleUid);
    var walkX = 0f;
    var prevLocalX = 0f;
    var reversals = 0;

    // Walk at 4 m/s across a 24 m/s vehicle for 1s, then stop for 0.5s.
    for (var tick = 1; tick <= 75; tick++)
    {
      localBody.Move(new Vector3(24f * 0.02f * tick, 0f, 0f), Quaternion.identity);
      _physics.SimulateStep();

      var walking = tick <= 50;
      if (walking) walkX += 4f * 0.02f;

      if (tick == 1 || tick % 5 == 0)
      {
        remoteBZdo.Set(ZDOVars.s_relPosHash, new Vector3(walkX, 1f, 0f));
        remoteBZdo.Set(ZDOVars.s_relRotHash, Quaternion.identity);
        remoteBZdo.Set(ZDOVars.s_velHash, walking ? new Vector3(4f, 0f, 0f) : Vector3.zero);
        remoteBZdo.DataRevision++;
      }

      _unity.Registry.FrameCount++;
      ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteBSync, 0.02f);
      ZSyncTransform_VehiclePatches.MonoUpdaters_FixedUpdate_Postfix();
      _physics.SimulateStep();

      for (var r = 0; r < 3; r++)
      {
        _physics.ApplyInterpolation(r / 3f);
        _unity.Registry.DeltaTime = 0.02f / 3f;
        ZSyncTransform_VehiclePatches.MonoUpdaters_Update_Postfix();
        ZSyncTransform_VehiclePatches.MonoUpdaters_LateUpdate_Postfix();

        var curLocalX = remoteBSync.transform.localPosition.x;
        if (walking && tick > 2 && curLocalX < prevLocalX - 0.0001f)
        {
          reversals++;
        }
        prevLocalX = curLocalX;
      }
    }

    Assert.That(reversals, Is.EqualTo(0), "Walking remote player must move monotonically across deck without jitter.");
    Assert.That(remoteBSync.transform.localPosition.x, Is.EqualTo(walkX).Within(0.05f),
      "Stopped remote player must settle cleanly at final deck position without runaway overshoot.");
    Assert.That(_physics.SyncTransformsCalls, Is.EqualTo(0));
  }

  [Test]
  public void AttachedPlayerAndOnboardSeatOrMountJoint_ResolvesAnchorCleanly()
  {
    var vehicleUid = new ZDOID(12L, 1u);
    var (_, _, piecesGo, _, _, onboard, _) = CreateVehicleRig(vehicleUid);

    // Mount a chair piece with a nested attach joint under VehiclePiecesContainer.
    var chairUid = new ZDOID(12L, 55u);
    var chairGo = new GameObject("OnboardChair");
    chairGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    chairGo.transform.localPosition = new Vector3(1f, 0.5f, 2f);
    var seatHolder = new GameObject("SeatHolder");
    seatHolder.transform.SetParent(chairGo.transform, worldPositionStays: false);
    var jointGo = new GameObject("attach_sit");
    jointGo.transform.SetParent(seatHolder.transform, worldPositionStays: false);
    jointGo.transform.localPosition = new Vector3(0f, 0.3f, 0f);
    NetSceneInstances[chairUid] = chairGo;

    // 1. Owner who is attached (m_attached == true) delegates to vanilla Player.GetRelativePosition.
    var (_, ownerPlayer, ownerSync, _, _, ownerZdo) = CreateCharacterRig("SeatedOwner", new ZDOID(100L, 5u), ownerId: 100L);
    typeof(Player).GetField("m_attached", AnyMember)!.SetValue(ownerPlayer, true);
    typeof(Player).GetField("m_attachPoint", AnyMember)!.SetValue(ownerPlayer, jointGo.transform);
    VehicleOnboardController.CharacterOnboardDataItems[ownerZdo.m_uid] = new WaterZoneCharacterData(ownerPlayer, onboard);

    var p = ZDOID.None;
    var j = string.Empty;
    var rp = Vector3.zero;
    var rr = Quaternion.identity;
    var rv = Vector3.zero;
    var res = false;
    Assert.That(
      ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(
        ownerSync, ownerZdo, ref p, ref j, ref rp, ref rr, ref rv, ref res),
      Is.True,
      "Attached player should let vanilla Player.GetRelativePosition encode the seat ZNetView.");

    // 2. Observer receiving SyncTransform -> chairUid + attachJoint="attach_sit" parents directly to attach_sit!
    var (remoteGo, _, remoteSync, remoteBody, _, remoteZdo) = CreateCharacterRig("SeatedRemote", new ZDOID(202L, 5u), ownerId: 202L);
    remoteZdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, chairUid);
    remoteZdo.Set(ZDOVars.s_attachJointHash, "attach_sit");
    remoteZdo.Set(ZDOVars.s_relPosHash, Vector3.zero);
    remoteZdo.Set(ZDOVars.s_relRotHash, Quaternion.identity);
    remoteZdo.DataRevision++;

    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    // Duplicate same-frame call is deduplicated cleanly.
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(remoteGo.transform.parent == jointGo.transform, Is.True);
    Assert.That(ZSyncTransform_VehiclePatches.IsRemoteCharacterTracked(remoteSync), Is.True);

    // Non-existent joint name falls back cleanly to chairGo.transform.
    remoteZdo.Set(ZDOVars.s_attachJointHash, "missing_joint");
    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(remoteGo.transform.parent == chairGo.transform, Is.True);

    // FixedUpdate uses chairGo.transform pose (anchor != pieces.transform) and moves remoteBody kinematically.
    ZSyncTransform_VehiclePatches.MonoUpdaters_FixedUpdate_Postfix();
    _physics.SimulateStep();
    Assert.That(_physics.GetOrCreateState(remoteBody).MoveCalls, Is.EqualTo(1));
  }

  [Test]
  public void BoardingDisembarkingOwnershipTransferScaleSyncAndVehicleDisable_RestoreBodyAndUnparentCleanly()
  {
    var vehicleUid = new ZDOID(13L, 1u);
    var (_, _, piecesGo, pieces, _, _, _) = CreateVehicleRig(vehicleUid);
    var (remoteGo, _, remoteSync, remoteBody, _, remoteZdo) = CreateCharacterRig("RemoteCreature", new ZDOID(203L, 1u), ownerId: 203L);
    remoteSync.m_syncScale = true;
    remoteBody.isKinematic = false;
    remoteBody.interpolation = RigidbodyInterpolation.Extrapolate;

    // 1. Board vehicle + sync non-uniform vector scale & scalar scale.
    remoteZdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, vehicleUid);
    remoteZdo.Set(ZDOVars.s_relPosHash, new Vector3(1f, 2f, 3f));
    remoteZdo.Set(ZDOVars.s_relRotHash, Quaternion.identity);
    remoteZdo.Set(ZDOVars.s_scaleHash, new Vector3(1.5f, 2f, 1.5f));
    remoteZdo.DataRevision++;

    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(remoteGo.transform.localScale, Is.EqualTo(new Vector3(1.5f, 2f, 1.5f)));
    Assert.That(remoteBody.isKinematic, Is.True);
    Assert.That(remoteBody.interpolation, Is.EqualTo(RigidbodyInterpolation.None));
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(1));

    // Scalar scale path
    remoteZdo.Set(ZDOVars.s_scaleHash, Vector3.zero);
    remoteZdo.Set(ZDOVars.s_scaleScalarHash, 2.25f);
    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(remoteGo.transform.localScale, Is.EqualTo(new Vector3(2.25f, 2.25f, 2.25f)));

    // External code unparents remoteGo -> Update re-parents it back to anchor automatically.
    remoteGo.transform.SetParent(null, worldPositionStays: true);
    ZSyncTransform_VehiclePatches.MonoUpdaters_Update_Postfix();
    Assert.That(remoteGo.transform.parent == piecesGo.transform, Is.True);

    // 2. Disembark (SyncTransform -> ZDOID.None) restores body state and unparents cleanly!
    remoteZdo.UpdateConnection(ZDOExtraData.ConnectionType.SyncTransform, ZDOID.None);
    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.True);
    Assert.That(remoteGo.transform.parent == null, Is.True);
    Assert.That(remoteBody.isKinematic, Is.False);
    Assert.That(remoteBody.interpolation, Is.EqualTo(RigidbodyInterpolation.Extrapolate));
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(0));

    // 3. Re-board, then simulate ownership transfer (!IsOwner -> IsOwner) -> Update purges & restores immediately!
    remoteZdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, vehicleUid);
    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(remoteBody.isKinematic, Is.True);
    remoteZdo.SetOwner(100L); // Now owned by local session (100L)
    ZSyncTransform_VehiclePatches.MonoUpdaters_Update_Postfix();
    Assert.That(remoteBody.isKinematic, Is.False);
    Assert.That(remoteGo.transform.parent == null, Is.True);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(0));

    // 4. Re-board two remote characters, disable vehicle -> FixedUpdate/LateUpdate detaches & unparents safely!
    remoteZdo.SetOwner(203L);
    var (remote2Go, _, remote2Sync, remote2Body, _, remote2Zdo) = CreateCharacterRig("Remote2", new ZDOID(204L, 1u), ownerId: 204L);
    remote2Zdo.SetConnection(ZDOExtraData.ConnectionType.SyncTransform, vehicleUid);
    remote2Zdo.Set(ZDOVars.s_relPosHash, Vector3.one);
    remote2Zdo.DataRevision++;

    _unity.Registry.FrameCount++;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remoteSync, 0.02f), Is.False);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(remote2Sync, 0.02f), Is.False);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(2));

    // OnDisable cleans up remote2 cleanly (exercises swap-remove in TrackedEntries).
    ZSyncTransform_VehiclePatches.ZSyncTransform_OnDisable_Postfix(remote2Sync);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(1));
    Assert.That(remote2Go.transform.parent == null, Is.True);
    Assert.That(remote2Body.isKinematic, Is.False);

    // Disabling vehicle GameObject causes LateUpdate/FixedUpdate to safely detach remaining character.
    piecesGo.SetActive(false);
    ZSyncTransform_VehiclePatches.MonoUpdaters_LateUpdate_Postfix();
    Assert.That(ZSyncTransform_VehiclePatches.TrackedRemoteCount, Is.EqualTo(0));
    Assert.That(remoteGo.transform.parent == null, Is.True);
    Assert.That(remoteBody.isKinematic, Is.False);
  }

  [Test]
  public void FallbackResolversAndDefensiveNullGuards_HandleAllEdgeCasesCleanly()
  {
    var vehicleUid = new ZDOID(14L, 1u);
    var (_, manager, piecesGo, pieces, localBody, _, _) = CreateVehicleRig(vehicleUid);
    var (charGo, player, sync, _, nview, zdo) = CreateCharacterRig("FallbackChar", new ZDOID(100L, 9u), ownerId: 100L);

    // 1. ResolveOwnerVehiclePiecesController: null, m_lastGroundBody fallback, transform.parent fallback, none.
    Assert.That(ZSyncTransform_VehiclePatches.ResolveOwnerVehiclePiecesController(null!), Is.Null);
    Assert.That(ZSyncTransform_VehiclePatches.ResolveOwnerVehiclePiecesController(player), Is.Null);

    typeof(Character).GetField("m_lastGroundBody", AnyMember)!.SetValue(player, localBody);
    Assert.That(ZSyncTransform_VehiclePatches.ResolveOwnerVehiclePiecesController(player), Is.SameAs(pieces));
    typeof(Character).GetField("m_lastGroundBody", AnyMember)!.SetValue(player, null);

    charGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    Assert.That(ZSyncTransform_VehiclePatches.ResolveOwnerVehiclePiecesController(player), Is.SameAs(pieces));
    charGo.transform.SetParent(null, worldPositionStays: false);

    // 2. Owner GetRelativePosition guards: null instance, non-character, no vehicle, invalid vehicle nview, non-finite pos.
    var p = ZDOID.None;
    var j = string.Empty;
    var rp = Vector3.zero;
    var rr = Quaternion.identity;
    var rv = Vector3.zero;
    var res = false;

    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(null!, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.True);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(sync, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.True);

    typeof(ZSyncTransform).GetField("m_character", AnyMember)!.SetValue(sync, null);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(sync, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.True);
    typeof(ZSyncTransform).GetField("m_character", AnyMember)!.SetValue(sync, player);

    // Invalid vehicle nview / null ZDO
    charGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);
    var savedNview = manager.m_nview;
    manager.m_nview = null!;
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(sync, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.True);
    manager.m_nview = savedNview;

    // Non-finite character position falls back cleanly.
    charGo.transform.position = new Vector3(float.NaN, 0f, 0f);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(sync, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.True);
    charGo.transform.position = Vector3.zero;

    // Valid owner call populates OwnerVelocityStates; OnDisable cleans it up.
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(sync, zdo, ref p, ref j, ref rp, ref rr, ref rv, ref res), Is.False);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedOwnerCount, Is.EqualTo(1));
    ZSyncTransform_VehiclePatches.ZSyncTransform_OnDisable_Postfix(null!);
    ZSyncTransform_VehiclePatches.ZSyncTransform_OnDisable_Postfix(sync);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedOwnerCount, Is.EqualTo(0));

    // 3. Observer ClientSync & TryResolveObserverVehicleAnchor guards:
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(null!, 0.02f), Is.True);
    Assert.That(ZSyncTransform_VehiclePatches.IsRemoteCharacterTracked(null), Is.False);

    // Invalid nview / null zdo
    typeof(ZSyncTransform).GetField("m_nview", AnyMember)!.SetValue(sync, null);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(sync, 0.02f), Is.True);
    typeof(ZSyncTransform).GetField("m_nview", AnyMember)!.SetValue(sync, nview);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, null);
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(sync, 0.02f), Is.True);
    typeof(ZNetView).GetField("m_zdo", AnyMember)!.SetValue(nview, zdo);

    // Owner returns true
    Assert.That(ZSyncTransform_VehiclePatches.ZSyncTransform_ClientSync_Prefix(sync, 0.02f), Is.True);

    // TryResolveObserverVehicleAnchor: none ZDO, missing instance, non-vehicle object, disabled pieces, null ZNetScene
    Assert.That(ZSyncTransform_VehiclePatches.TryResolveObserverVehicleAnchor(ZDOID.None, "", out _, out _), Is.False);
    Assert.That(ZSyncTransform_VehiclePatches.TryResolveObserverVehicleAnchor(new ZDOID(999L, 999u), "", out _, out _), Is.False);

    var shoreGo = new GameObject("ShoreRock");
    var shoreUid = new ZDOID(888L, 1u);
    NetSceneInstances[shoreUid] = shoreGo;
    Assert.That(ZSyncTransform_VehiclePatches.TryResolveObserverVehicleAnchor(shoreUid, "", out _, out _), Is.False);

    piecesGo.SetActive(false);
    Assert.That(ZSyncTransform_VehiclePatches.TryResolveObserverVehicleAnchor(vehicleUid, "", out _, out _), Is.False);
    piecesGo.SetActive(true);

    ZNetSceneInstanceField.SetValue(null, null);
    Assert.That(ZSyncTransform_VehiclePatches.TryResolveObserverVehicleAnchor(vehicleUid, "", out _, out _), Is.False);
  }

  [Test]
  public void OwnerEdgeClimbingPlayer_EncodesVehicleRelativePoseWithoutDynamicAttachJoint()
  {
    var vehicleUid = new ZDOID(701L, 1u);
    var (vehicleGo, manager, piecesGo, pieces, _, _, _) = CreateVehicleRig(vehicleUid);
    piecesGo.transform.position = new Vector3(40f, 5f, -15f);
    piecesGo.transform.rotation = Quaternion.identity;

    var (charGo, player, sync, _, _, zdo) = CreateCharacterRig("EdgeClimber", new ZDOID(702L, 1u), ownerId: 100L, isPlayer: true);

    // Configure an active edge-climbing player attached to a dynamic client-local attach point
    var hullComp = (ConvexHullComponent)FormatterServices.GetUninitializedObject(typeof(ConvexHullComponent));
    _unity.Registry.RegisterComponent(piecesGo, hullComp);
    hullComp.parentTransform = piecesGo.transform;
    pieces.convexHullComponent = hullComp;

    var climbComp = charGo.AddComponent<VehicleEdgeClimbComponent>();
    var dynamicAttach = new GameObject(VehicleEdgeClimbComponent.AttachPointObjectName).transform;
    dynamicAttach.SetParent(piecesGo.transform, false);
    dynamicAttach.localPosition = new Vector3(0f, 1.5f, 4.38f);
    charGo.transform.position = dynamicAttach.position;
    charGo.transform.rotation = dynamicAttach.rotation;

    typeof(Player).GetField("m_attached", AnyMember)!.SetValue(player, true);
    typeof(Player).GetField("m_attachPoint", AnyMember)!.SetValue(player, dynamicAttach);
    typeof(VehicleEdgeClimbComponent).GetProperty(nameof(VehicleEdgeClimbComponent.CurrentState), AnyMember)!.SetValue(climbComp, global::ValheimVehicles.SharedScripts.EdgeClimb.EdgeClimbState.Climbing);
    typeof(VehicleEdgeClimbComponent).GetField("_activeVehicle", AnyMember)!.SetValue(climbComp, manager);

    var parent = ZDOID.None;
    var attachJoint = "stale";
    var relPos = Vector3.zero;
    var relRot = Quaternion.identity;
    var relVel = Vector3.zero;
    var result = false;

    var runOriginal = ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(
      sync,
      zdo,
      ref parent,
      ref attachJoint,
      ref relPos,
      ref relRot,
      ref relVel,
      ref result);

    Assert.That(runOriginal, Is.False, "Edge-climbing owner should encode pose relative to VehicleManager rather than vanilla dynamic attachJoint.");
    Assert.That(result, Is.True);
    Assert.That(parent, Is.EqualTo(vehicleUid));
    Assert.That(attachJoint, Is.EqualTo(string.Empty));
    Assert.That(Vector3.Distance(relPos, new Vector3(0f, 1.5f, 4.38f)), Is.LessThan(1e-3f));
    Assert.That(vehicleGo, Is.Not.Null);
  }

  [Test]
  public void OwnerTeleportingCharacter_SkipsVehicleRelativeEncodingAndClearsVelocityState()
  {
    var vehicleUid = new ZDOID(710L, 1u);
    var (_, _, piecesGo, _, _, _, _) = CreateVehicleRig(vehicleUid);
    piecesGo.transform.position = new Vector3(20f, 5f, 10f);

    var (charGo, player, sync, _, _, zdo) = CreateCharacterRig("TeleportingOwner", new ZDOID(711L, 1u), ownerId: 100L, isPlayer: true);
    charGo.transform.SetParent(piecesGo.transform, worldPositionStays: false);

    var parent = ZDOID.None;
    var attachJoint = string.Empty;
    var relPos = Vector3.zero;
    var relRot = Quaternion.identity;
    var relVel = Vector3.zero;
    var result = false;

    // Seed owner velocity state while not teleporting.
    Assert.That(
      ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(
        sync, zdo, ref parent, ref attachJoint, ref relPos, ref relRot, ref relVel, ref result),
      Is.False);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedOwnerCount, Is.EqualTo(1));

    // Once teleporting begins, fall through to vanilla and clear OwnerVelocityStates.
    typeof(Player).GetField("m_teleporting", AnyMember)!.SetValue(player, true);
    parent = ZDOID.None;
    result = false;
    Assert.That(
      ZSyncTransform_VehiclePatches.ZSyncTransform_GetRelativePosition_Prefix(
        sync, zdo, ref parent, ref attachJoint, ref relPos, ref relRot, ref relVel, ref result),
      Is.True);
    Assert.That(ZSyncTransform_VehiclePatches.TrackedOwnerCount, Is.EqualTo(0));
    Assert.That(parent, Is.EqualTo(ZDOID.None));
    Assert.That(result, Is.False);
  }
}
