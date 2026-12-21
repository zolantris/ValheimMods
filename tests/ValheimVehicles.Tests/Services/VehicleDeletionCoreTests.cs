using System.Collections.Generic;
using NSubstitute;
using NUnit.Framework;
using ValheimVehicles.Services;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests.Services;

[TestFixture]
public class VehicleDeletionCoreTests
{
  private static readonly int WaterHash = VehicleDeletionCore.WaterVehiclePrefabHash;
  private static readonly int LandHash = VehicleDeletionCore.LandVehiclePrefabHash;
  private static readonly int RailHash = VehicleDeletionCore.RailVehiclePrefabHash;
  private const int PieceHash = 10001;
  private const int SwivelHash = 10002;

  [Test]
  public void VehicleZdoKey_EqualityAndNoneSemantics()
  {
    var none = VehicleZdoKey.None;
    var a = new VehicleZdoKey(100L, 1U);
    var aCopy = new VehicleZdoKey(100L, 1U);
    var b = new VehicleZdoKey(100L, 2U);
    var c = new VehicleZdoKey(200L, 1U);

    Assert.That(none.IsNone, Is.True);
    Assert.That(a.IsNone, Is.False);
    Assert.That(a == aCopy, Is.True);
    Assert.That(a != b, Is.True);
    Assert.That(a != c, Is.True);
    Assert.That(a.Equals((object)aCopy), Is.True);
    Assert.That(a.Equals("not-a-key"), Is.False);
    Assert.That(a.GetHashCode(), Is.EqualTo(aCopy.GetHashCode()));
    Assert.That(a.ToString(), Is.EqualTo("100:1"));
  }

  [Test]
  public void PrefabHashChecks_IdentifyAllVehicleVariantsOnly()
  {
    Assert.That(VehicleDeletionCore.IsVehiclePrefabHash(WaterHash), Is.True);
    Assert.That(VehicleDeletionCore.IsVehiclePrefabHash(LandHash), Is.True);
    Assert.That(VehicleDeletionCore.IsVehiclePrefabHash(RailHash), Is.True);
    Assert.That(VehicleDeletionCore.IsVehiclePrefabHash(PieceHash), Is.False);
    Assert.That(VehicleDeletionCore.IsVehiclePrefabHash(0), Is.False);

    Assert.That(VehicleDeletionCore.IsRailVehiclePrefabHash(RailHash), Is.True);
    Assert.That(VehicleDeletionCore.IsRailVehiclePrefabHash(WaterHash), Is.False);
    Assert.That(VehicleDeletionCore.IsRailVehiclePrefabHash(LandHash), Is.False);
  }

  [TestCase(false, false, false, VehicleDeletionTransport.LocalAuthoritative)]
  [TestCase(true, true, false, VehicleDeletionTransport.LocalAuthoritative)]
  [TestCase(true, true, true, VehicleDeletionTransport.LocalAuthoritative)]
  [TestCase(true, false, true, VehicleDeletionTransport.RemoteServerRpc)]
  [TestCase(true, false, false, VehicleDeletionTransport.Unavailable)]
  public void ResolveTransport_RoutesClientToServerRpcAndHostLocally(
    bool hasZNet,
    bool isServer,
    bool hasRoutedRpc,
    VehicleDeletionTransport expected)
  {
    var actual = VehicleDeletionCore.ResolveTransport(hasZNet, isServer, hasRoutedRpc);
    Assert.That(actual, Is.EqualTo(expected));
  }

  [Test]
  public void IsAuthorized_EnforcesPerModePermissions()
  {
    // EmptyVehicle is always authorized; server safety is enforced by verifying 0 child ZDOs.
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.EmptyVehicle, false, false, false, false, 0, 10),
      Is.True);

    // ForceDestroy requires server/host, admin, or AllowDebugCommandsForNonAdmins.
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.ForceDestroy, false, false, false, false, 5, 10),
      Is.False);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.ForceDestroy, true, false, false, false, 5, 10),
      Is.True);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.ForceDestroy, false, true, false, false, 5, 10),
      Is.True);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.ForceDestroy, false, false, true, false, 5, 10),
      Is.True);

    // SelfDestruct follows RailSelfDestructPolicy.
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.SelfDestruct, false, false, false, false, 2, 10),
      Is.False);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.SelfDestruct, false, false, false, true, 10, 10),
      Is.True);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.SelfDestruct, false, false, false, true, 11, 10),
      Is.False);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.SelfDestruct, false, true, false, true, 100, 10),
      Is.True);
    Assert.That(
      VehicleDeletionCore.IsAuthorized(VehicleDeletionMode.SelfDestruct, true, false, false, true, 100, 10),
      Is.True);

    // Invalid mode is rejected.
    Assert.That(
      VehicleDeletionCore.IsAuthorized((VehicleDeletionMode)99, true, true, true, true, 0, 10),
      Is.False);
  }

  [Test]
  public void BuildDeletionPlan_RejectsNullNoneOrNonVehicleTarget()
  {
    var nullPlan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.ForceDestroy, null, null);
    Assert.That(nullPlan.CanProceed, Is.False);
    Assert.That(nullPlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.InvalidTarget));

    var noneKeyTarget = new WorldZdoRecord(VehicleZdoKey.None, WaterHash, 10, 0);
    var nonePlan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.EmptyVehicle, noneKeyTarget, null);
    Assert.That(nonePlan.CanProceed, Is.False);
    Assert.That(nonePlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.InvalidTarget));

    var pieceTarget = new WorldZdoRecord(new VehicleZdoKey(1L, 1U), PieceHash, 10, 0);
    var piecePlan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.ForceDestroy, pieceTarget, null);
    Assert.That(piecePlan.CanProceed, Is.False);
    Assert.That(piecePlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.InvalidTarget));
  }

  [Test]
  public void BuildDeletionPlan_EmptyVehicle_ReadyWhenZeroChildZdosExist()
  {
    var vehicleKey = new VehicleZdoKey(1L, 10U);
    var target = new WorldZdoRecord(vehicleKey, RailHash, 777, 0);
    var world = new List<WorldZdoRecord>
    {
      target,
      new(VehicleZdoKey.None, PieceHash, 0, 777),
      new(new VehicleZdoKey(2L, 20U), PieceHash, 0, 999), // different vehicle
      new(new VehicleZdoKey(2L, 21U), PieceHash, 0, 0)    // world piece
    };

    var plan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.EmptyVehicle, target, world);

    Assert.That(plan.CanProceed, Is.True);
    Assert.That(plan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.ReadyToDestroy));
    Assert.That(plan.RootVehicleKey, Is.EqualTo(vehicleKey));
    Assert.That(plan.ChildPieceKeysToDestroy, Is.Empty);
    Assert.That(plan.TotalChildPieceCount, Is.EqualTo(0));
  }

  [Test]
  public void BuildDeletionPlan_EmptyVehicle_WaitsWhenOnlyInFlightLastPieceRemains()
  {
    var vehicleKey = new VehicleZdoKey(1L, 10U);
    var lastPieceKey = new VehicleZdoKey(2L, 50U);
    var target = new WorldZdoRecord(vehicleKey, WaterHash, 555, 0);
    var world = new List<WorldZdoRecord>
    {
      target,
      new(lastPieceKey, PieceHash, 0, 555)
    };

    var plan = VehicleDeletionCore.BuildDeletionPlan(
      VehicleDeletionMode.EmptyVehicle,
      target,
      world,
      excludingPieceKey: lastPieceKey);

    Assert.That(plan.CanProceed, Is.False);
    Assert.That(plan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.WaitForInFlightPiece));
    Assert.That(plan.TotalChildPieceCount, Is.EqualTo(1));
  }

  [Test]
  public void BuildDeletionPlan_EmptyVehicle_DeclinesWhenOtherPiecesOrDockedVehiclesOrFabricationActive()
  {
    var vehicleKey = new VehicleZdoKey(1L, 10U);
    var lastPieceKey = new VehicleZdoKey(2L, 50U);
    var remainingPieceKey = new VehicleZdoKey(2L, 51U);
    var target = new WorldZdoRecord(vehicleKey, LandHash, 555, 0);

    // Blocked by fabrication even with 0 pieces
    var fabPlan = VehicleDeletionCore.BuildDeletionPlan(
      VehicleDeletionMode.EmptyVehicle,
      target,
      new List<WorldZdoRecord> { target },
      isFabricating: true);
    Assert.That(fabPlan.CanProceed, Is.False);
    Assert.That(fabPlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.BlockedByFabrication));

    // Blocked when another piece remains alongside the excluded piece
    var multiPiecePlan = VehicleDeletionCore.BuildDeletionPlan(
      VehicleDeletionMode.EmptyVehicle,
      target,
      new List<WorldZdoRecord>
      {
        target,
        new(lastPieceKey, PieceHash, 0, 555),
        new(remainingPieceKey, PieceHash, 0, 555)
      },
      excludingPieceKey: lastPieceKey);
    Assert.That(multiPiecePlan.CanProceed, Is.False);
    Assert.That(multiPiecePlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.HasRemainingPieces));
    Assert.That(multiPiecePlan.TotalChildPieceCount, Is.EqualTo(2));

    // Blocked when a docked child vehicle is still attached
    var dockedPlan = VehicleDeletionCore.BuildDeletionPlan(
      VehicleDeletionMode.EmptyVehicle,
      target,
      new List<WorldZdoRecord>
      {
        target,
        new(new VehicleZdoKey(3L, 99U), WaterHash, 888, 555)
      });
    Assert.That(dockedPlan.CanProceed, Is.False);
    Assert.That(dockedPlan.EmptyStatus, Is.EqualTo(EmptyVehicleCheckStatus.HasRemainingPieces));
    Assert.That(dockedPlan.DockedChildVehicleKeysToUnparent, Has.Count.EqualTo(1));
  }

  [Test]
  public void BuildDeletionPlan_ForceDestroy_CollectsDirectAndSwivelChildrenAndUnparentsDockedVehicles()
  {
    var vehicleKey = new VehicleZdoKey(1L, 10U);
    var directPieceKey = new VehicleZdoKey(2L, 20U);
    var swivelKey = new VehicleZdoKey(2L, 21U);
    var swivelChildKey = new VehicleZdoKey(2L, 22U);
    var swivelChildWithBothIdsKey = new VehicleZdoKey(2L, 23U);
    var dockedVehicleKey = new VehicleZdoKey(3L, 30U);
    var unrelatedSwivelChildKey = new VehicleZdoKey(4L, 40U);
    var vehicleOnSwivelKey = new VehicleZdoKey(5L, 50U);

    var target = new WorldZdoRecord(vehicleKey, WaterHash, 500, 0);
    var world = new List<WorldZdoRecord>
    {
      target,
      new(directPieceKey, PieceHash, 0, 500),
      new(swivelKey, SwivelHash, 600, 500),
      new(swivelChildKey, PieceHash, 0, 0, swivelParentId: 600),
      new(swivelChildWithBothIdsKey, PieceHash, 0, 500, swivelParentId: 600),
      new(dockedVehicleKey, LandHash, 700, 500),
      new(unrelatedSwivelChildKey, PieceHash, 0, 0, swivelParentId: 999),
      new(vehicleOnSwivelKey, RailHash, 800, 0, swivelParentId: 600),
      new(VehicleZdoKey.None, PieceHash, 0, 0, swivelParentId: 600)
    };

    var plan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.ForceDestroy, target, world);

    Assert.That(plan.CanProceed, Is.True);
    Assert.That(plan.RootVehicleKey, Is.EqualTo(vehicleKey));
    Assert.That(plan.TotalChildPieceCount, Is.EqualTo(4));
    Assert.That(plan.ChildPieceKeysToDestroy, Is.EquivalentTo(new[]
    {
      directPieceKey,
      swivelKey,
      swivelChildWithBothIdsKey,
      swivelChildKey
    }));
    Assert.That(plan.DockedChildVehicleKeysToUnparent, Is.EqualTo(new[] { dockedVehicleKey }));
  }

  [Test]
  public void ExecutePlan_UnparentsDockedVehiclesThenDestroysChildrenThenRootThenCleansRegistries()
  {
    var host = Substitute.For<IVehicleZdoDeletionHost>();
    var dockedKey = new VehicleZdoKey(3L, 30U);
    var piece1 = new VehicleZdoKey(2L, 20U);
    var piece2 = new VehicleZdoKey(2L, 21U);
    var rootKey = new VehicleZdoKey(1L, 10U);

    host.ClaimAndDestroyZdo(piece1).Returns(true);
    host.ClaimAndDestroyZdo(piece2).Returns(false); // simulate already-gone piece
    host.ClaimAndDestroyZdo(rootKey).Returns(true);

    var plan = new VehicleDeletionPlan(
      canProceed: true,
      emptyStatus: EmptyVehicleCheckStatus.ReadyToDestroy,
      rootVehicleKey: rootKey,
      childPieceKeysToDestroy: new[] { piece1, VehicleZdoKey.None, piece2 },
      dockedChildVehicleKeysToUnparent: new[] { VehicleZdoKey.None, dockedKey },
      totalChildPieceCount: 2);

    var destroyed = VehicleDeletionCore.ExecutePlan(plan, persistentVehicleId: 500, host);

    Assert.That(destroyed, Is.EqualTo(2));
    Received.InOrder(() =>
    {
      host.UnparentDockedVehicle(dockedKey);
      host.ClaimAndDestroyZdo(piece1);
      host.ClaimAndDestroyZdo(piece2);
      host.ClaimAndDestroyZdo(rootKey);
      host.CleanupVehicleRegistries(500);
    });
    host.DidNotReceive().UnparentDockedVehicle(VehicleZdoKey.None);
    host.DidNotReceive().ClaimAndDestroyZdo(VehicleZdoKey.None);
  }

  [Test]
  public void ExecutePlan_HandlesNullDisabledOrZeroPersistentIdGracefully()
  {
    var host = Substitute.For<IVehicleZdoDeletionHost>();

    Assert.That(VehicleDeletionCore.ExecutePlan(null, 10, host), Is.EqualTo(0));
    Assert.That(
      VehicleDeletionCore.ExecutePlan(
        new VehicleDeletionPlan(false, EmptyVehicleCheckStatus.HasRemainingPieces, new VehicleZdoKey(1, 1), new VehicleZdoKey[0], new VehicleZdoKey[0], 1),
        10,
        host),
      Is.EqualTo(0));
    Assert.That(
      VehicleDeletionCore.ExecutePlan(
        new VehicleDeletionPlan(true, EmptyVehicleCheckStatus.ReadyToDestroy, new VehicleZdoKey(1, 1), new VehicleZdoKey[0], new VehicleZdoKey[0], 0),
        10,
        null),
      Is.EqualTo(0));
    Assert.That(
      VehicleDeletionCore.ExecutePlan(
        new VehicleDeletionPlan(true, EmptyVehicleCheckStatus.ReadyToDestroy, VehicleZdoKey.None, new VehicleZdoKey[0], new VehicleZdoKey[0], 0),
        10,
        host),
      Is.EqualTo(0));

    // When persistentVehicleId == 0, still destroys root ZDO but skips CleanupVehicleRegistries(0)
    var rootKey = new VehicleZdoKey(1, 5);
    host.ClaimAndDestroyZdo(rootKey).Returns(true);
    var count = VehicleDeletionCore.ExecutePlan(
      new VehicleDeletionPlan(true, EmptyVehicleCheckStatus.ReadyToDestroy, rootKey, new VehicleZdoKey[0], new VehicleZdoKey[0], 0),
      persistentVehicleId: 0,
      host);

    Assert.That(count, Is.EqualTo(1));
    host.DidNotReceive().CleanupVehicleRegistries(Arg.Any<int>());
  }

  [Test]
  public void CanDestroyVehicle_AllowsEmptyActivatedVehicleEvenWithStaleZdoPieceCount()
  {
    // Regression: on dedicated server, a non-owner client removing the last piece can see stale MBPieceCount > 0 in ZDO.
    Assert.That(
      VehicleDeletionCore.CanDestroyVehicle(
        hasValidController: true,
        loadedPieceCount: 0,
        livePendingPieceCount: 0,
        reportedZdoPieceCount: 1,
        isActivationComplete: true),
      Is.True);

    // While activation is still running, positive reported ZDO piece count protects streaming vehicles.
    Assert.That(
      VehicleDeletionCore.CanDestroyVehicle(
        hasValidController: true,
        loadedPieceCount: 0,
        livePendingPieceCount: 0,
        reportedZdoPieceCount: 5,
        isActivationComplete: false),
      Is.False);

    Assert.That(
      VehicleDeletionCore.CanDestroyVehicle(
        hasValidController: true,
        loadedPieceCount: 0,
        livePendingPieceCount: 0,
        reportedZdoPieceCount: 0,
        isActivationComplete: false),
      Is.True);

    // Rejects invalid controller, loaded pieces, or live pending pieces.
    Assert.That(VehicleDeletionCore.CanDestroyVehicle(false, 0, 0, 0, true), Is.False);
    Assert.That(VehicleDeletionCore.CanDestroyVehicle(true, 1, 0, 0, true), Is.False);
    Assert.That(VehicleDeletionCore.CanDestroyVehicle(true, 0, 1, 0, true), Is.False);
  }

  [Test]
  public void ShouldTriggerEmptyVehicleDeletion_RespectsAllSafetyGuards()
  {
    Assert.That(
      VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 0, 0, false, false, false),
      Is.True);

    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(false, 0, 0, false, false, false), Is.False);
    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 1, 0, false, false, false), Is.False);
    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 0, 1, false, false, false), Is.False);
    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 0, 0, true, false, false), Is.False);
    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 0, 0, false, true, false), Is.False);
    Assert.That(VehicleDeletionCore.ShouldTriggerEmptyVehicleDeletion(true, 0, 0, false, false, true), Is.False);
  }

  [Test]
  public void ShouldAutoCleanupZeroPieceVehicle_EnforcesGracePeriodCooldownAndGuards()
  {
    // First attempt after grace period succeeds.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        isInitComplete: true,
        isActivationComplete: true,
        loadedPieceCount: 0,
        livePendingPieceCount: 0,
        isVehicleDestroying: false,
        hasRunCleanup: false,
        isFabricating: false,
        elapsedSinceInitSeconds: 5f,
        currentTimeSeconds: 20f,
        lastAttemptTimeSeconds: -1f),
      Is.True);

    // Before grace period: blocked.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 4.9f, 20f, -1f),
      Is.False);

    // Within retry cooldown: blocked.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 10f, 23f, 20f),
      Is.False);

    // After retry cooldown: allowed.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 15f, 25f, 20f),
      Is.True);

    // Clock reset (currentTime < lastAttemptTime): allowed.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 15f, 10f, 20f),
      Is.True);

    // Non-finite / negative edge cases.
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, float.NaN, 20f, -1f),
      Is.False);
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 10f, float.PositiveInfinity, -1f),
      Is.False);
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 10f, 20f, float.NaN, minGraceSeconds: -1f, retryIntervalSeconds: -1f),
      Is.True);
    Assert.That(
      VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(
        true, true, 0, 0, false, false, false, 10f, 24f, 20f, minGraceSeconds: float.NaN, retryIntervalSeconds: float.NaN),
      Is.False);

    // State guards block cleanup.
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(false, true, 0, 0, false, false, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, false, 0, 0, false, false, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, true, 1, 0, false, false, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, true, 0, 1, false, false, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, true, 0, 0, true, false, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, true, 0, 0, false, true, false, 10f, 20f, -1f), Is.False);
    Assert.That(VehicleDeletionCore.ShouldAutoCleanupZeroPieceVehicle(true, true, 0, 0, false, false, true, 10f, 20f, -1f), Is.False);
  }

  [Test]
  public void DeleteAllItemsOnly_RequiresAdminOrServer_AndDestroysChildrenWithoutRoot()
  {
    Assert.That(
      VehicleDeletionCore.IsAuthorized(
        VehicleDeletionMode.DeleteAllItemsOnly,
        isServerOrHost: false,
        isAdmin: false,
        allowDebugForNonAdmins: true,
        isRailVehicle: false,
        childPieceCount: 5,
        maxSelfDestructPiecesForPlayers: 10),
      Is.False);

    Assert.That(
      VehicleDeletionCore.IsAuthorized(
        VehicleDeletionMode.DeleteAllItemsOnly,
        isServerOrHost: false,
        isAdmin: true,
        allowDebugForNonAdmins: false,
        isRailVehicle: false,
        childPieceCount: 5,
        maxSelfDestructPiecesForPlayers: 10),
      Is.True);

    Assert.That(
      VehicleDeletionCore.IsAuthorized(
        VehicleDeletionMode.DeleteAllItemsOnly,
        isServerOrHost: true,
        isAdmin: false,
        allowDebugForNonAdmins: false,
        isRailVehicle: false,
        childPieceCount: 5,
        maxSelfDestructPiecesForPlayers: 10),
      Is.True);

    var vehicleKey = new VehicleZdoKey(1L, 100U);
    var pieceKey = new VehicleZdoKey(2L, 200U);
    var swivelKey = new VehicleZdoKey(2L, 201U);
    var swivelChildKey = new VehicleZdoKey(2L, 202U);

    var target = new WorldZdoRecord(vehicleKey, WaterHash, 500, 0);
    var world = new List<WorldZdoRecord>
    {
      target,
      new(pieceKey, PieceHash, 0, 500),
      new(swivelKey, SwivelHash, 600, 500),
      new(swivelChildKey, PieceHash, 0, 0, swivelParentId: 600)
    };

    var plan = VehicleDeletionCore.BuildDeletionPlan(VehicleDeletionMode.DeleteAllItemsOnly, target, world);

    Assert.That(plan.CanProceed, Is.True);
    Assert.That(plan.DestroyRootVehicle, Is.False);
    Assert.That(plan.ChildPieceKeysToDestroy, Is.EquivalentTo(new[] { pieceKey, swivelKey, swivelChildKey }));

    var host = Substitute.For<IVehicleZdoDeletionHost>();
    host.ClaimAndDestroyZdo(Arg.Any<VehicleZdoKey>()).Returns(true);

    var destroyed = VehicleDeletionCore.ExecutePlan(plan, persistentVehicleId: 500, host);

    Assert.That(destroyed, Is.EqualTo(3));
    host.Received(1).ClaimAndDestroyZdo(pieceKey);
    host.Received(1).ClaimAndDestroyZdo(swivelKey);
    host.Received(1).ClaimAndDestroyZdo(swivelChildKey);
    host.DidNotReceive().ClaimAndDestroyZdo(vehicleKey);
    host.Received(1).CleanupVehicleRegistries(500);
  }
}
