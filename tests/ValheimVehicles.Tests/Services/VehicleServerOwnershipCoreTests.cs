using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleServerOwnershipCoreTests
{
  [TestCase(false, false, false)]
  [TestCase(false, true, false)]
  [TestCase(true, false, false)]
  [TestCase(true, true, true)]
  public void IsDedicatedServer_And_ShouldRunClientControlHandoff_MatchTruthTable(
    bool hasZNet,
    bool isDedicated,
    bool expectedDedicated)
  {
    Assert.That(
      VehicleServerOwnershipCore.IsDedicatedServer(hasZNet, isDedicated),
      Is.EqualTo(expectedDedicated));

    Assert.That(
      VehicleServerOwnershipCore.ShouldRunClientControlHandoff(hasZNet, isDedicated),
      Is.EqualTo(!expectedDedicated));
  }

  [Test]
  public void ShouldAttemptDedicatedOwnershipHandoff_RespectsOwnershipAndCooldown()
  {
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(false, true, 10f, -1f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, false, 10f, -1f),
      Is.False);

    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, float.NaN, -1f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, float.PositiveInfinity, -1f),
      Is.False);

    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, -1f),
      Is.True);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, float.NaN),
      Is.True);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, float.PositiveInfinity),
      Is.True);

    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 5f, 10f),
      Is.True);

    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.2f, 10f, 0.5f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.5f, 10f, 0.5f),
      Is.True);

    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.2f, 10f, -1f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.6f, 10f, float.NaN),
      Is.True);
  }

  [Test]
  public void IsEligibleClientPeer_ValidatesReadinessUidAndXZRange()
  {
    const long serverUid = 999L;
    var vehiclePos = new Vector3(100f, -4000f, 200f);
    var maxRangeSqr = 128f * 128f;

    var ok = VehicleServerOwnershipCore.IsEligibleClientPeer(
      42L,
      serverUid,
      true,
      vehiclePos,
      new Vector3(110f, 30f, 200f),
      maxRangeSqr,
      out var distSqr);
    Assert.That(ok, Is.True);
    Assert.That(distSqr, Is.EqualTo(100f).Within(1e-3f));

    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(
        42L, serverUid, true, vehiclePos, new Vector3(228f, 0f, 200f), maxRangeSqr, out _),
      Is.True);

    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(
        42L, serverUid, true, vehiclePos, new Vector3(229f, 0f, 200f), maxRangeSqr, out var outDist),
      Is.False);
    Assert.That(float.IsPositiveInfinity(outDist), Is.True);

    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(42L, serverUid, false, vehiclePos, vehiclePos, maxRangeSqr, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(0L, serverUid, true, vehiclePos, vehiclePos, maxRangeSqr, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(serverUid, serverUid, true, vehiclePos, vehiclePos, maxRangeSqr, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(42L, serverUid, true, vehiclePos, vehiclePos, -1f, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(42L, serverUid, true, vehiclePos, vehiclePos, float.NaN, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(42L, serverUid, true, vehiclePos, new Vector3(float.NaN, 0f, 0f), maxRangeSqr, out _),
      Is.False);
  }

  [Test]
  public void TrySelectClientOwner_SelectsNearestEligibleOrPreferredPeer()
  {
    const long serverUid = 100L;
    var vehiclePos = new Vector3(0f, 30f, 0f);

    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, null, 128f, out var noneUid),
      Is.False);
    Assert.That(noneUid, Is.EqualTo(0L));
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, new List<ClientPeerSnapshot>(), 128f, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, new[] { new ClientPeerSnapshot(1L, vehiclePos, true) }, -5f, out _),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, new[] { new ClientPeerSnapshot(1L, vehiclePos, true) }, float.NaN, out _),
      Is.False);

    var peers = new[]
    {
      new ClientPeerSnapshot(serverUid, new Vector3(1f, 30f, 0f), true),
      new ClientPeerSnapshot(200L, new Vector3(5f, 30f, 0f), false),
      new ClientPeerSnapshot(201L, new Vector3(200f, 30f, 0f), true),
      new ClientPeerSnapshot(202L, new Vector3(80f, 30f, 0f), true),
      new ClientPeerSnapshot(203L, new Vector3(25f, 30f, 0f), true),
    };

    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, peers, 128f, out var nearestUid),
      Is.True);
    Assert.That(nearestUid, Is.EqualTo(203L));

    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 202L, peers, 128f, out var preferredUid),
      Is.True);
    Assert.That(preferredUid, Is.EqualTo(202L));

    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 200L, peers, 128f, out var fallbackUid),
      Is.True);
    Assert.That(fallbackUid, Is.EqualTo(203L));

    var ineligibleOnly = new[]
    {
      new ClientPeerSnapshot(serverUid, vehiclePos, true),
      new ClientPeerSnapshot(300L, new Vector3(500f, 0f, 0f), true)
    };
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, ineligibleOnly, 128f, out var noMatchUid),
      Is.False);
    Assert.That(noMatchUid, Is.EqualTo(0L));
  }

  [Test]
  public void ResolveTargetZdoOwnerUid_PrefersValidClientPeerAndRejectsDedicatedServerUid()
  {
    const long serverUid = 100L;

    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(555L, 666L, serverUid, isDedicated: true),
      Is.EqualTo(555L));

    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(serverUid, 666L, serverUid, isDedicated: true),
      Is.EqualTo(666L));
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, 666L, serverUid, isDedicated: true),
      Is.EqualTo(666L));

    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, serverUid, serverUid, isDedicated: true),
      Is.EqualTo(0L));
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, 0L, serverUid, isDedicated: true),
      Is.EqualTo(0L));

    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(serverUid, 0L, serverUid, isDedicated: false),
      Is.EqualTo(serverUid));
  }

  [Test]
  public void ResolveControlRequestResponseNotification_NeverTriggersWithoutLocalPlayer_Issue363Regression()
  {
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: false,
        localPlayerId: 0L,
        targetPlayerId: 12345L,
        previousPlayerId: 0L),
      Is.EqualTo(ControlRequestNotification.None));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: false,
        hasLocalPlayer: false,
        localPlayerId: 0L,
        targetPlayerId: 0L,
        previousPlayerId: 0L),
      Is.EqualTo(ControlRequestNotification.None));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 0L,
        targetPlayerId: 12345L,
        previousPlayerId: 0L),
      Is.EqualTo(ControlRequestNotification.None));
  }

  [Test]
  public void ResolveControlRequestResponseNotification_ReturnsExpectedHudMessagesForClients()
  {
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 111L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.EjectedFromWheel));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 111L,
        targetPlayerId: 111L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 333L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: false,
        hasLocalPlayer: true,
        localPlayerId: 222L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.WheelInUse));

    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: false,
        hasLocalPlayer: true,
        localPlayerId: 333L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));
  }

  [Test]
  public void RailVehicles_NeverAllowZSyncTransformSyncOrDedicatedOwnershipHandoff()
  {
    Assert.That(VehicleServerOwnershipCore.ShouldAllowZSyncTransformSync(isRailVehicle: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowZSyncTransformSync(isRailVehicle: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(isRailVehicle: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(isRailVehicle: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(isRailVehicle: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(isRailVehicle: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldSyncPhysicsBeforePieceUpdate(isRailVehicle: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldSyncPhysicsBeforePieceUpdate(isRailVehicle: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdo(isRailVehicle: true, isServer: false, isZdoOwner: false), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdo(isRailVehicle: true, isServer: true, isZdoOwner: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdo(isRailVehicle: true, isServer: false, isZdoOwner: true), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdo(isRailVehicle: false, isServer: false, isZdoOwner: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.IsRailVehiclePrefabHash(12345, 12345), Is.True);
    Assert.That(VehicleServerOwnershipCore.IsRailVehiclePrefabHash(12345, 67890), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldSyncRailPieceZdoPositions(1f, 0f, 0.25f), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldSyncRailPieceZdoPositions(0.2f, 0f, 0.25f), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldSyncRailPieceZdoPositions(float.NaN, 0f, 0.25f), Is.False);

    Assert.That(
      VehicleServerOwnershipCore.ShouldHandOffDedicatedOwnershipForVehicle(
        isRailVehicle: true,
        isDedicated: true,
        isZdoOwner: true,
        currentTime: 100f,
        lastAttemptTime: 0f),
      Is.False);

    Assert.That(
      VehicleServerOwnershipCore.ShouldHandOffDedicatedOwnershipForVehicle(
        isRailVehicle: false,
        isDedicated: true,
        isZdoOwner: true,
        currentTime: 100f,
        lastAttemptTime: 0f),
      Is.True);

    // Non-owner Water/Land vehicle kinematic & ZDO-write guards
    Assert.That(VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(isRailVehicle: false, isNonOwnerManagedByZSync: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(isRailVehicle: false, isNonOwnerManagedByZSync: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldRunPiecesKinematicSync(isRailVehicle: true, isNonOwnerManagedByZSync: false), Is.False);

    Assert.That(VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(false, false, hasOwner: true, isOwner: false, syncPhysicsOnAllClients: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(false, false, hasOwner: true, isOwner: true, syncPhysicsOnAllClients: false), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(false, false, hasOwner: true, isOwner: false, syncPhysicsOnAllClients: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(true, false, hasOwner: true, isOwner: true, syncPhysicsOnAllClients: true), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldNonOwnerVehicleBeKinematic(false, true, hasOwner: true, isOwner: true, syncPhysicsOnAllClients: true), Is.True);

    Assert.That(VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(isRailVehicle: false, isZdoOwner: true), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(isRailVehicle: false, isZdoOwner: false), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowClientUpdateAllPieces(isRailVehicle: true, isZdoOwner: true), Is.False);

    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(false, isServer: false, isZdoOwner: false, hasZdoOwner: true), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(false, isServer: false, isZdoOwner: true, hasZdoOwner: true), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(false, isServer: false, isZdoOwner: false, hasZdoOwner: false), Is.True);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(true, isServer: false, isZdoOwner: false, hasZdoOwner: false), Is.False);
    Assert.That(VehicleServerOwnershipCore.ShouldAllowForceUpdateVehicleZdoForPeer(true, isServer: true, isZdoOwner: false, hasZdoOwner: true), Is.True);
  }
}
