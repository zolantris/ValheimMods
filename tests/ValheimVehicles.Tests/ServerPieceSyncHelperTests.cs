using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Helpers;

namespace ValheimVehicles.Tests;

[TestFixture]
public class ServerPieceSyncHelperTests
{
  [Test]
  public void ShouldRunServerPieceSync_TrueWhenAuthoritativeServerIncludingSingleplayer()
  {
    Assert.That(ServerPieceSyncHelper.ShouldRunServerPieceSync(hasZNet: true, isServer: true), Is.True);
    Assert.That(ServerPieceSyncHelper.ShouldRunServerPieceSync(hasZNet: true, isServer: false), Is.False);
    Assert.That(ServerPieceSyncHelper.ShouldRunServerPieceSync(hasZNet: false, isServer: true), Is.False);
  }

  [Test]
  public void ResolveVehiclePosition_UsesLivePositionWhenAvailable()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(1, 2, 3), new Vector3(9, 9, 9));
    Assert.That(r, Is.EqualTo(new Vector3(1, 2, 3)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackToZdoWhenVehicleUnloaded()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(null, new Vector3(9, 9, 9));
    Assert.That(r, Is.EqualTo(new Vector3(9, 9, 9)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackWhenLiveIsNaN()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(float.NaN, 0, 0), new Vector3(4, 5, 6));
    Assert.That(r, Is.EqualTo(new Vector3(4, 5, 6)));
  }

  [Test]
  public void ResolveVehiclePosition_FallsBackWhenLiveIsInfinite()
  {
    var r = ServerPieceSyncHelper.ResolveVehiclePosition(new Vector3(0, float.PositiveInfinity, 0), new Vector3(4, 5, 6));
    Assert.That(r, Is.EqualTo(new Vector3(4, 5, 6)));
  }

  [Test]
  public void ResolvePieceTargetPosition_AddsOffsetOnlyWhenEnabledAndFinite()
  {
    var vehiclePos = new Vector3(100f, 10f, 200f);
    var offset = new Vector3(2f, 3f, -1f);

    Assert.That(
      ServerPieceSyncHelper.ResolvePieceTargetPosition(vehiclePos, offset, useActualPiecePosition: false),
      Is.EqualTo(vehiclePos));

    Assert.That(
      ServerPieceSyncHelper.ResolvePieceTargetPosition(vehiclePos, offset, useActualPiecePosition: true),
      Is.EqualTo(new Vector3(102f, 13f, 199f)));

    Assert.That(
      ServerPieceSyncHelper.ResolvePieceTargetPosition(vehiclePos, new Vector3(0f, float.NaN, 0f), useActualPiecePosition: true),
      Is.EqualTo(vehiclePos));
  }

  [Test]
  public void ResolvePieceTargetPosition_RotatesLocalOffsetByVehicleRotation()
  {
    var vehiclePos = new Vector3(10f, 5f, 20f);
    var offset = new Vector3(0f, 0f, 4f);
    // +90 deg around Y constructed without Quaternion.Euler native ECall.
    var halfAngle = 45f * Mathf.Deg2Rad;
    var rotation = new Quaternion(0f, Mathf.Sin(halfAngle), 0f, Mathf.Cos(halfAngle));

    var rotated = ServerPieceSyncHelper.ResolvePieceTargetPosition(
      vehiclePos,
      rotation,
      offset,
      useActualPiecePosition: true);

    Assert.That(rotated.x, Is.EqualTo(14f).Within(1e-4f));
    Assert.That(rotated.y, Is.EqualTo(5f).Within(1e-4f));
    Assert.That(rotated.z, Is.EqualTo(20f).Within(1e-4f));
  }

  [Test]
  public void EvaluatePieceSync_SkipsWhenTargetIsNonFinite()
  {
    var d = ServerPieceSyncHelper.EvaluatePieceSync(
      Vector3.zero,
      new Vector3(float.NaN, 0f, 0f),
      sectorChanged: true,
      isPieceOwnedByServer: false,
      hasPieceOwner: false,
      isVehicleOwnedByServer: true,
      isSinglePlayer: false);

    Assert.That(d.ShouldUpdatePosition, Is.False);
    Assert.That(d.ShouldClaimOwner, Is.False);
    Assert.That(d.ShouldForceSend, Is.False);
  }

  [Test]
  public void EvaluatePieceSync_RailVehicleDoesNotMicroSyncSameSector()
  {
    var sameSector = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(10f, 0f, 10f),
      new Vector3(20f, 0f, 10f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: true,
      isRailVehicle: true);
    Assert.That(sameSector.ShouldUpdatePosition, Is.False);

    var sectorChange = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(10f, 0f, 10f),
      new Vector3(500f, 0f, 10f),
      sectorChanged: true,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: true,
      isRailVehicle: true);
    Assert.That(sectorChange.ShouldUpdatePosition, Is.True);
  }

  [Test]
  public void EvaluatePieceSync_SkipsAlreadySyncedPieceInSameSector()
  {
    var d = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(10f, 0f, 10f),
      new Vector3(11f, 0f, 10f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: false);

    Assert.That(d.ShouldUpdatePosition, Is.False);
    Assert.That(d.ShouldClaimOwner, Is.False);
    Assert.That(d.ShouldForceSend, Is.False);
  }

  [Test]
  public void EvaluatePieceSync_ServerOwnedVehicle_ClaimsClientOwnedPieceAndForceSends_Regression()
  {
    // Regression: RailVehicle departs Station 1 -> Station 2 while player at Station 1 still owns piece ZDOs.
    var d = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(0f, 0f, 0f),
      new Vector3(10f, 0f, 0f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: false);

    Assert.That(d.ShouldUpdatePosition, Is.True);
    Assert.That(d.ShouldClaimOwner, Is.True);
    Assert.That(d.ShouldForceSend, Is.True);
  }

  [Test]
  public void EvaluatePieceSync_ClientOwnedVehicle_SameSectorWithinTakeoverRange_AvoidsOwnershipThrash()
  {
    var d = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(0f, 0f, 0f),
      new Vector3(10f, 0f, 0f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: false,
      isSinglePlayer: false);

    Assert.That(d.ShouldUpdatePosition, Is.False);
    Assert.That(d.ShouldClaimOwner, Is.False);
    Assert.That(d.ShouldForceSend, Is.False);
  }

  [Test]
  public void EvaluatePieceSync_ClientOwnedVehicle_CrossSectorOrFarDesync_ClaimsOwnershipAndForceSends()
  {
    var crossSector = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(0f, 0f, 0f),
      new Vector3(5f, 0f, 0f),
      sectorChanged: true,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: false,
      isSinglePlayer: false);

    Assert.That(crossSector.ShouldUpdatePosition, Is.True);
    Assert.That(crossSector.ShouldClaimOwner, Is.True);
    Assert.That(crossSector.ShouldForceSend, Is.True);

    var farDesync = ServerPieceSyncHelper.EvaluatePieceSync(
      new Vector3(0f, 0f, 0f),
      new Vector3(20f, 0f, 0f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: true,
      isVehicleOwnedByServer: false,
      isSinglePlayer: false);

    Assert.That(farDesync.ShouldUpdatePosition, Is.True);
    Assert.That(farDesync.ShouldClaimOwner, Is.True);
    Assert.That(farDesync.ShouldForceSend, Is.True);
  }

  [Test]
  public void EvaluatePieceSync_OrphanedPiece_ClaimsOwnership()
  {
    var d = ServerPieceSyncHelper.EvaluatePieceSync(
      Vector3.zero,
      new Vector3(5f, 0f, 0f),
      sectorChanged: false,
      isPieceOwnedByServer: false,
      hasPieceOwner: false,
      isVehicleOwnedByServer: false,
      isSinglePlayer: false);

    Assert.That(d.ShouldUpdatePosition, Is.True);
    Assert.That(d.ShouldClaimOwner, Is.True);
    Assert.That(d.ShouldForceSend, Is.True);
  }

  [Test]
  public void EvaluatePieceSync_ServerOwnedPiece_UpdatesWithoutReclaimingOwner_AndSkipsForceSendInSingleplayer()
  {
    var sp = ServerPieceSyncHelper.EvaluatePieceSync(
      Vector3.zero,
      new Vector3(100f, 0f, 0f),
      sectorChanged: true,
      isPieceOwnedByServer: true,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: true);

    Assert.That(sp.ShouldUpdatePosition, Is.True);
    Assert.That(sp.ShouldClaimOwner, Is.False);
    Assert.That(sp.ShouldForceSend, Is.False);

    var mp = ServerPieceSyncHelper.EvaluatePieceSync(
      Vector3.zero,
      new Vector3(100f, 0f, 0f),
      sectorChanged: true,
      isPieceOwnedByServer: true,
      hasPieceOwner: true,
      isVehicleOwnedByServer: true,
      isSinglePlayer: false);

    Assert.That(mp.ShouldUpdatePosition, Is.True);
    Assert.That(mp.ShouldClaimOwner, Is.False);
    Assert.That(mp.ShouldForceSend, Is.True);
  }

  [Test]
  public void EvaluateLoadedPieceResync_SkipsWhenParentLoadedOrTargetNonFiniteOrSmallDelta()
  {
    var parentLoaded = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
      Vector3.zero,
      new Vector3(500f, 0f, 0f),
      sectorChanged: true,
      isParentLoaded: true,
      isPieceOwnedByLocal: true,
      isAuthoritativeMultiplayerServer: false);
    Assert.That(parentLoaded.ShouldUpdatePosition, Is.False);

    var nanTarget = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
      Vector3.zero,
      new Vector3(float.NaN, 0f, 0f),
      sectorChanged: true,
      isParentLoaded: false,
      isPieceOwnedByLocal: true,
      isAuthoritativeMultiplayerServer: false);
    Assert.That(nanTarget.ShouldUpdatePosition, Is.False);

    var smallDeltaSameSector = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
      Vector3.zero,
      new Vector3(20f, 0f, 0f),
      sectorChanged: false,
      isParentLoaded: false,
      isPieceOwnedByLocal: true,
      isAuthoritativeMultiplayerServer: false);
    Assert.That(smallDeltaSameSector.ShouldUpdatePosition, Is.False);
  }

  [Test]
  public void EvaluateLoadedPieceResync_RelocatesStrandedPieceOnBigDeltaOrSectorMismatch()
  {
    // Client standing at Station 1 with unparented piece while RailVehicle ZDO is at Station 2.
    var clientRemoteOwned = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
      Vector3.zero,
      new Vector3(500f, 0f, 0f),
      sectorChanged: true,
      isParentLoaded: false,
      isPieceOwnedByLocal: false,
      isAuthoritativeMultiplayerServer: false);
    Assert.That(clientRemoteOwned.ShouldUpdatePosition, Is.True);
    Assert.That(clientRemoteOwned.ShouldClaimOwner, Is.True);
    Assert.That(clientRemoteOwned.ShouldForceSend, Is.False);

    // Same sector but > 32m delta while parent is unloaded; local already owns piece on dedicated server.
    var serverLocalOwned = ServerPieceSyncHelper.EvaluateLoadedPieceResync(
      Vector3.zero,
      new Vector3(40f, 0f, 0f),
      sectorChanged: false,
      isParentLoaded: false,
      isPieceOwnedByLocal: true,
      isAuthoritativeMultiplayerServer: true);
    Assert.That(serverLocalOwned.ShouldUpdatePosition, Is.True);
    Assert.That(serverLocalOwned.ShouldClaimOwner, Is.False);
    Assert.That(serverLocalOwned.ShouldForceSend, Is.True);
  }


  [Test]
  public void GetSweepDelaySeconds_IsNeverMinutesLong_Regression()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(10, 1f), Is.EqualTo(0.99f).Within(1e-4f));
  }

  [Test]
  public void GetSweepDelaySeconds_ClampsToZeroWhenSweepSlowerThanInterval()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(5000, 1f), Is.EqualTo(0f));
  }

  [Test]
  public void GetSweepDelaySeconds_HandlesNaNAndTinyIntervals()
  {
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(0, float.NaN), Is.EqualTo(0.1f).Within(1e-4f));
    Assert.That(ServerPieceSyncHelper.GetSweepDelaySeconds(0, 0f), Is.EqualTo(0.1f).Within(1e-4f));
  }

  [Test]
  public void MigratePortalSectorEntry_RemovesAllStaleSectorsAndDeduplicatesTarget()
  {
    var portal = "vehicle1";
    var otherPortal = "basePortal";
    var map = new Dictionary<int, List<string>>
    {
      [1] = new() { portal },
      [2] = new() { portal, otherPortal },
      [3] = new() { portal, portal }
    };

    var changed = ServerPieceSyncHelper.MigratePortalSectorEntry(map, portal, 3);

    Assert.That(changed, Is.True);
    Assert.That(map.ContainsKey(1), Is.False, "Empty stale sector bucket should be pruned");
    Assert.That(map[2], Is.EqualTo(new[] { otherPortal }));
    Assert.That(map[3], Is.EqualTo(new[] { portal }), "Duplicates in target sector should be removed");

    // Calling again when already clean is a no-op.
    Assert.That(ServerPieceSyncHelper.MigratePortalSectorEntry(map, portal, 3), Is.False);
  }

  [Test]
  public void MigratePortalSectorEntry_CreatesNewSectorBucketAndGuardsNulls()
  {
    Assert.That(ServerPieceSyncHelper.MigratePortalSectorEntry<int, string>(null!, "p", 1), Is.False);
    var map = new Dictionary<int, List<string>> { [1] = null! };
    Assert.That(ServerPieceSyncHelper.MigratePortalSectorEntry<int, string>(map, null!, 1), Is.False);

    Assert.That(ServerPieceSyncHelper.MigratePortalSectorEntry(map, "p", 5), Is.True);
    Assert.That(map[5], Is.EqualTo(new[] { "p" }));
  }
}
