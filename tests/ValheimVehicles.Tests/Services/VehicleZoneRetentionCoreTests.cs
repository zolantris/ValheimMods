using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Services;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleZoneRetentionCoreTests
{
  [Test]
  public void IsFinite_ValidatesAllComponents()
  {
    Assert.That(VehicleZoneRetentionCore.IsFinite(new Vector3(1f, -2f, 3f)), Is.True);
    Assert.That(VehicleZoneRetentionCore.IsFinite(new Vector3(float.NaN, 0f, 0f)), Is.False);
    Assert.That(VehicleZoneRetentionCore.IsFinite(new Vector3(0f, float.PositiveInfinity, 0f)), Is.False);
    Assert.That(VehicleZoneRetentionCore.IsFinite(new Vector3(0f, 0f, float.NegativeInfinity)), Is.False);
  }

  [TestCase(0f, 128f)]
  [TestCase(-50f, 128f)]
  [TestCase(float.NaN, 128f)]
  [TestCase(float.PositiveInfinity, 128f)]
  [TestCase(20f, 128f)]
  [TestCase(100f, 164f)]
  [TestCase(200f, 264f)]
  public void ComputeMaxRetentionRadius_ClampsToMinimumAndPadsLargeHulls(float hullRadius, float expected)
  {
    Assert.That(VehicleZoneRetentionCore.ComputeMaxRetentionRadius(hullRadius), Is.EqualTo(expected).Within(0.001f));
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_RetainsWhenOnboardAndWithinProximity()
  {
    var retain = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      isVehicleActive: true,
      hasLocalPlayer: true,
      isLocalPlayerDead: false,
      isLocalPlayerTeleporting: false,
      isPlayerAssociatedWithVehicle: true,
      isPlayerAttachedOrControlling: false,
      playerPosition: new Vector3(1000f, 50f, 1000f),
      teleportTargetPosition: Vector3.zero,
      vehiclePosition: new Vector3(1010f, 50f, 1000f));

    Assert.That(retain, Is.True);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_RejectsWhenInactiveOrDeadOrUnassociated()
  {
    var pos = new Vector3(100f, 10f, 100f);

    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      false, true, false, false, true, true, pos, pos, pos), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, false, false, false, true, true, pos, pos, pos), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, true, false, true, true, pos, pos, pos), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, false, false, true, pos, pos, pos), Is.False);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_RejectsNonFinitePositions()
  {
    var valid = new Vector3(10f, 5f, 10f);
    var nan = new Vector3(float.NaN, 0f, 0f);

    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, false, true, true, valid, valid, nan), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, false, true, false, nan, valid, valid), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, true, true, true, valid, nan, valid), Is.False);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_AttachedOrControllingRetainsWithoutTeleport()
  {
    var retain = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      isVehicleActive: true,
      hasLocalPlayer: true,
      isLocalPlayerDead: false,
      isLocalPlayerTeleporting: false,
      isPlayerAssociatedWithVehicle: true,
      isPlayerAttachedOrControlling: true,
      playerPosition: new Vector3(500f, 50f, 0f),
      teleportTargetPosition: Vector3.zero,
      vehiclePosition: Vector3.zero);

    Assert.That(retain, Is.True);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_RejectsWhenPlayerFarAwayAndNotAttached()
  {
    var retain = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      isVehicleActive: true,
      hasLocalPlayer: true,
      isLocalPlayerDead: false,
      isLocalPlayerTeleporting: false,
      isPlayerAssociatedWithVehicle: true,
      isPlayerAttachedOrControlling: false,
      playerPosition: new Vector3(250f, 0f, 0f),
      teleportTargetPosition: Vector3.zero,
      vehiclePosition: Vector3.zero,
      hullRadius: 10f);

    Assert.That(retain, Is.False);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_LargeHullPadsRetentionRadius()
  {
    var nearBigHull = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, false, true, false,
      playerPosition: new Vector3(180f, 0f, 0f),
      teleportTargetPosition: Vector3.zero,
      vehiclePosition: Vector3.zero,
      hullRadius: 150f);

    var beyondBigHull = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      true, true, false, false, true, false,
      playerPosition: new Vector3(250f, 0f, 0f),
      teleportTargetPosition: Vector3.zero,
      vehiclePosition: Vector3.zero,
      hullRadius: 150f);

    Assert.That(nearBigHull, Is.True);
    Assert.That(beyondBigHull, Is.False);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_WhenTeleportingAway_ReturnsFalseToAllowCleanUnload()
  {
    // Player stepped into a shipboard portal heading 5000m away; transform hasn't moved yet.
    var retain = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      isVehicleActive: true,
      hasLocalPlayer: true,
      isLocalPlayerDead: false,
      isLocalPlayerTeleporting: true,
      isPlayerAssociatedWithVehicle: true,
      isPlayerAttachedOrControlling: true,
      playerPosition: new Vector3(100f, 20f, 100f),
      teleportTargetPosition: new Vector3(5100f, 20f, 100f),
      vehiclePosition: new Vector3(100f, 20f, 100f));

    Assert.That(retain, Is.False);
  }

  [Test]
  public void ShouldRetainOccupiedVehicle_WhenTeleportingToVehicle_RetainsDestinationVehicle()
  {
    var retain = VehicleZoneRetentionCore.ShouldRetainOccupiedVehicle(
      isVehicleActive: true,
      hasLocalPlayer: true,
      isLocalPlayerDead: false,
      isLocalPlayerTeleporting: true,
      isPlayerAssociatedWithVehicle: true,
      isPlayerAttachedOrControlling: false,
      playerPosition: new Vector3(0f, 0f, 0f),
      teleportTargetPosition: new Vector3(5005f, 20f, 100f),
      vehiclePosition: new Vector3(5000f, 20f, 100f));

    Assert.That(retain, Is.True);
  }

  [Test]
  public void ShouldRetainOccupiedSwivel_MatchesOccupiedProximityAndTeleportRules()
  {
    var pos = new Vector3(20f, 5f, 20f);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedSwivel(
      true, true, false, false, true, false, pos, Vector3.zero, pos), Is.True);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainOccupiedSwivel(
      true, true, false, true, true, true, pos, new Vector3(2000f, 0f, 0f), pos), Is.False);
  }

  [Test]
  public void AddAncestorVehicleIds_WalksActiveParentChainAndGuardsCyclesAndDepth()
  {
    var destination = new HashSet<int> { 10 };
    var map = new Dictionary<int, int>
    {
      [10] = 20,
      [20] = 30,
      [30] = 40
    };

    VehicleZoneRetentionCore.AddAncestorVehicleIds(
      10, map, destination, id => id != 40);

    Assert.That(destination, Is.EquivalentTo(new[] { 10, 20, 30 }));

    // Cycle protection (A -> B -> A)
    var cyclicDest = new HashSet<int> { 1 };
    var cyclicMap = new Dictionary<int, int> { [1] = 2, [2] = 1 };
    VehicleZoneRetentionCore.AddAncestorVehicleIds(1, cyclicMap, cyclicDest, _ => true);
    Assert.That(cyclicDest, Is.EquivalentTo(new[] { 1, 2 }));

    // Self-loop and null/zero guards
    var selfMap = new Dictionary<int, int> { [5] = 5 };
    var selfDest = new HashSet<int> { 5 };
    VehicleZoneRetentionCore.AddAncestorVehicleIds(5, selfMap, selfDest, _ => true);
    Assert.That(selfDest, Is.EquivalentTo(new[] { 5 }));

    Assert.DoesNotThrow(() => VehicleZoneRetentionCore.AddAncestorVehicleIds(0, map, selfDest, _ => true));
    Assert.DoesNotThrow(() => VehicleZoneRetentionCore.AddAncestorVehicleIds(10, null, selfDest, _ => true));
    Assert.DoesNotThrow(() => VehicleZoneRetentionCore.AddAncestorVehicleIds(10, map, null, _ => true));
    Assert.DoesNotThrow(() => VehicleZoneRetentionCore.AddAncestorVehicleIds(10, map, selfDest, null));
  }

  [Test]
  public void ShouldRetainByParentIds_UsesDistinctPredicatesForVehiclesSwivelsAndTempPieces()
  {
    var vehicleChecks = new List<int>();
    var swivelChecks = new List<int>();

    bool IsVehicleActive(int id)
    {
      vehicleChecks.Add(id);
      return id == 100;
    }

    bool IsSwivelActive(int id)
    {
      swivelChecks.Add(id);
      return id == 200;
    }

    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(100, 0, 0, IsVehicleActive, IsSwivelActive), Is.True);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(0, 200, 0, IsVehicleActive, IsSwivelActive), Is.True);
    Assert.That(swivelChecks, Is.EqualTo(new[] { 200 }));
    Assert.That(vehicleChecks, Is.EqualTo(new[] { 100 }),
      "Swivel parent ID must never be looked up in the vehicle instance registry.");

    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(0, 0, 100, IsVehicleActive, IsSwivelActive), Is.True);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(999, 888, 777, IsVehicleActive, IsSwivelActive), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(0, 0, 0, IsVehicleActive, IsSwivelActive), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldRetainByParentIds(100, 200, 100, null, null), Is.False);
  }

  [Test]
  public void ShouldFlushReferencePosition_EnforcesServerPeerThrottleAndDistanceRules()
  {
    var origin = new Vector3(0f, 20f, 0f);
    var moved20m = new Vector3(20f, 20f, 0f);
    var moved5m = new Vector3(5f, 20f, 0f);
    var moved40m = new Vector3(40f, 20f, 0f);

    // Server or not ready -> never flush
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      true, true, true, moved20m, origin, true, 10f, 9f, true), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, false, true, moved20m, origin, true, 10f, 9f, true), Is.False);

    // Invalid inputs / missing baseline -> false
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, new Vector3(float.NaN, 0f, 0f), origin, true, 10f, 9f, true), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, origin, true, float.NaN, 9f, true), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, origin, false, 10f, 9f, true), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, new Vector3(float.PositiveInfinity, 0f, 0f), true, 10f, 9f, true), Is.False);

    // Throttled under 0.2s
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, origin, true, 10.1f, 10.0f, true), Is.False);

    // On vehicle: >= 16m or zoneChanged after >= 0.2s -> flush
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, origin, true, 10.25f, 10.0f, false), Is.True);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved5m, origin, true, 10.25f, 10.0f, true), Is.True);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved5m, origin, true, 10.25f, 10.0f, false), Is.False);

    // Off vehicle: requires >= 32m rapid movement
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, false, moved20m, origin, true, 10.25f, 10.0f, true), Is.False);
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, false, moved40m, origin, true, 10.25f, 10.0f, false), Is.True);

    // Negative elapsed (clock reset) still allows flush when moved
    Assert.That(VehicleZoneRetentionCore.ShouldFlushReferencePosition(
      false, true, true, moved20m, origin, true, 1.0f, 50.0f, false), Is.True);
  }
}
