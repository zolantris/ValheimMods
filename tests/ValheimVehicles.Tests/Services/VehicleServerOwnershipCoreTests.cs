using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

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
    // Non-dedicated or non-owner never hands off
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(false, true, 10f, -1f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, false, 10f, -1f),
      Is.False);

    // Invalid current time is rejected
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, float.NaN, -1f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, float.PositiveInfinity, -1f),
      Is.False);

    // First attempt (negative or non-finite lastAttemptTime) is allowed immediately
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, -1f),
      Is.True);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, float.NaN),
      Is.True);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10f, float.PositiveInfinity),
      Is.True);

    // Clock reset / backwards time allows attempt
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 5f, 10f),
      Is.True);

    // Within cooldown is throttled; at/after cooldown is allowed
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.2f, 10f, 0.5f),
      Is.False);
    Assert.That(
      VehicleServerOwnershipCore.ShouldAttemptDedicatedOwnershipHandoff(true, true, 10.5f, 10f, 0.5f),
      Is.True);

    // Negative or NaN cooldown falls back to default (0.5s)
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

    // Ready peer within XZ range is eligible regardless of Y height difference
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

    // Exact boundary distance is eligible
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(
        42L, serverUid, true, vehiclePos, new Vector3(228f, 0f, 200f), maxRangeSqr, out _),
      Is.True);

    // Beyond max range is ineligible
    Assert.That(
      VehicleServerOwnershipCore.IsEligibleClientPeer(
        42L, serverUid, true, vehiclePos, new Vector3(229f, 0f, 200f), maxRangeSqr, out var outDist),
      Is.False);
    Assert.That(float.IsPositiveInfinity(outDist), Is.True);

    // Unready, zero UID, server UID, negative/NaN range, or NaN peer position are ineligible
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

    // Null, empty, or invalid range returns false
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
      new ClientPeerSnapshot(serverUid, new Vector3(1f, 30f, 0f), true),     // server itself - ignored
      new ClientPeerSnapshot(200L, new Vector3(5f, 30f, 0f), false),         // not ready - ignored
      new ClientPeerSnapshot(201L, new Vector3(200f, 30f, 0f), true),        // out of range - ignored
      new ClientPeerSnapshot(202L, new Vector3(80f, 30f, 0f), true),         // eligible, farther
      new ClientPeerSnapshot(203L, new Vector3(25f, 30f, 0f), true),         // eligible, nearest
    };

    // Without preferred peer, picks nearest ready peer (203)
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 0L, peers, 128f, out var nearestUid),
      Is.True);
    Assert.That(nearestUid, Is.EqualTo(203L));

    // With preferred peer (controlling player 202), prefers 202 even though 203 is closer
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 202L, peers, 128f, out var preferredUid),
      Is.True);
    Assert.That(preferredUid, Is.EqualTo(202L));

    // If preferred peer is unready (200), falls back to nearest eligible (203)
    Assert.That(
      VehicleServerOwnershipCore.TrySelectClientOwner(vehiclePos, serverUid, 200L, peers, 128f, out var fallbackUid),
      Is.True);
    Assert.That(fallbackUid, Is.EqualTo(203L));

    // If no peers are eligible, returns false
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

    // Valid player owner peer UID is returned
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(555L, 666L, serverUid, isDedicated: true),
      Is.EqualTo(555L));

    // Dedicated server rejects its own session UID and falls back to RPC sender
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(serverUid, 666L, serverUid, isDedicated: true),
      Is.EqualTo(666L));
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, 666L, serverUid, isDedicated: true),
      Is.EqualTo(666L));

    // Dedicated server returns 0 when both candidate UIDs are invalid or equal to server UID
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, serverUid, serverUid, isDedicated: true),
      Is.EqualTo(0L));
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(0L, 0L, serverUid, isDedicated: true),
      Is.EqualTo(0L));

    // Listen server (non-dedicated) allows host's own session UID
    Assert.That(
      VehicleServerOwnershipCore.ResolveTargetZdoOwnerUid(serverUid, 0L, serverUid, isDedicated: false),
      Is.EqualTo(serverUid));
  }

  [Test]
  public void ResolveControlRequestResponseNotification_NeverTriggersWithoutLocalPlayer_Issue363Regression()
  {
    // Issue #363 regression: on a dedicated server, Player.m_localPlayer is null
    // and Player.GetPlayer(0L) is also null. Previously null == null evaluated true
    // and threw NullReferenceException on Player.m_localPlayer.Message(...).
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

    // Local player with ID 0 is treated as absent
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
    // Granted: previous controller is local player and someone else took over -> EjectedFromWheel
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 111L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.EjectedFromWheel));

    // Granted: local player reclaimed their own wheel -> None
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 111L,
        targetPlayerId: 111L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));

    // Granted: unrelated player -> None
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: true,
        hasLocalPlayer: true,
        localPlayerId: 333L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));

    // Denied: requester is local player -> WheelInUse
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: false,
        hasLocalPlayer: true,
        localPlayerId: 222L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.WheelInUse));

    // Denied: requester is another player -> None
    Assert.That(
      VehicleServerOwnershipCore.ResolveControlRequestResponseNotification(
        granted: false,
        hasLocalPlayer: true,
        localPlayerId: 333L,
        targetPlayerId: 222L,
        previousPlayerId: 111L),
      Is.EqualTo(ControlRequestNotification.None));
  }
}
