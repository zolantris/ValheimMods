using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DynamicLocations.API;
using DynamicLocations.Controllers;
using DynamicLocations.Patches;
using DynamicLocations.Structs;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.ModSupport;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;

namespace ValheimVehicles.Tests;

[TestFixture]
public class DynamicLocationsLoginTests
{
  [TearDown]
  public void TearDown()
  {
    ReferencePositionRetentionCore.ClearRetention();
  }
  private sealed class TestLoginIntegration : DynamicLoginIntegration
  {
    public TestLoginIntegration(IntegrationConfig config) : base(config)
    {
    }
  }

  [Test]
  public void IntegrationConfig_ComputePrefabHash_UsesStableHashCode()
  {
    var expectedWater = IntegrationConfig.ComputePrefabHash(PrefabNames.WaterVehicleShip);
    var expectedRail = IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle);

    var config = new IntegrationConfig("test.guid", "TestPlugin", "1.0.0", PrefabNames.WaterVehicleShip);

    Assert.That(config.LoginPrefabHashCode, Is.EqualTo(expectedWater));
    Assert.That(IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle), Is.EqualTo(expectedRail));
    Assert.That(IntegrationConfig.ComputePrefabHash(string.Empty), Is.EqualTo(0));
    Assert.That(IntegrationConfig.ComputePrefabHash(null), Is.EqualTo(0));
    Assert.Throws<Exception>(() => _ = new IntegrationConfig());
  }

  [Test]
  public void DynamicLoginIntegration_PropertiesAndMatch_WorkAsExpected()
  {
    var config = new IntegrationConfig("test.guid", "TestPlugin", "1.2.3", PrefabNames.WaterVehicleShip)
    {
      ShouldFreezePlayer = true,
      Priority = 0,
      MovementTimeout = 1000
    };
    config.RunBeforePlugins.Add("other.before");
    config.RunAfterPlugins.Add("other.after");

    var integration = new TestLoginIntegration(config);
    Assert.That(integration.LoginPrefabHashCode, Is.EqualTo(config.LoginPrefabHashCode));
    Assert.That(integration.Guid, Is.EqualTo("test.guid"));
    Assert.That(integration.Name, Is.EqualTo("TestPlugin"));
    Assert.That(integration.Version, Is.EqualTo("1.2.3"));
    Assert.That(integration.ShouldFreezePlayer, Is.True);
    Assert.That(integration.RunBeforePlugins, Is.EquivalentTo(new[] { "other.before" }));
    Assert.That(integration.RunAfterPlugins, Is.EquivalentTo(new[] { "other.after" }));
    Assert.That(integration.Priority, Is.EqualTo(999));
    Assert.That(integration.MovementTimeoutMs, Is.EqualTo(5000));
    Assert.That(integration.IsComplete, Is.False);
    Assert.That(integration.Config.Name, Is.EqualTo("TestPlugin"));

    var zeroHashConfig = new IntegrationConfig("test.zero", "Zero", "1.0.0", string.Empty)
    {
      Priority = 10
    };
    var zeroIntegration = new TestLoginIntegration(zeroHashConfig);
    Assert.That(zeroIntegration.Priority, Is.EqualTo(10));
    var emptyZdo = CreateZdoWithPrefab(0);
    Assert.That(zeroIntegration.OnLoginMatchZdoPrefab(emptyZdo), Is.False);

    var vehicleIntegration = new DynamicLocationsLoginIntegration(config);
    Assert.That(vehicleIntegration.OnLoginMatchZdoPrefab(null!), Is.False);
    var railZdo = CreateZdoWithPrefab(IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle));
    Assert.That(vehicleIntegration.OnLoginMatchZdoPrefab(railZdo), Is.True);

    var nonVehicleZdo = CreateZdoWithPrefab(IntegrationConfig.ComputePrefabHash("WoodFloor"));
    Assert.That(vehicleIntegration.OnLoginMatchZdoPrefab(nonVehicleZdo), Is.False);

    var matchingZdo = CreateZdoWithPrefab(config.LoginPrefabHashCode);
    Assert.That(integration.OnLoginMatchZdoPrefab(matchingZdo), Is.True);
  }

  [Test]
  public void DynamicLocationsPatches_ShouldRunSpawnRedirect_GuardsNullAndFlags()
  {
    Assert.That(DynamicLocationsPatches.ShouldRunSpawnRedirect(false, true, true, true), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRunSpawnRedirect(true, false, true, true), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRunSpawnRedirect(true, true, false, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRunSpawnRedirect(true, true, true, false), Is.True);
    Assert.That(DynamicLocationsPatches.ShouldRunSpawnRedirect(true, true, false, true), Is.True);
    Assert.That(PlayerSpawnController.Instances, Is.Not.Null);
    Assert.That(PlayerSpawnController.Timers, Is.Not.Null);
  }

  [Test]
  public void DynamicLocationsPatches_ShouldRedirectToLogout_RespectsVanillaFlagStoredKeyAndGuards()
  {
    // Disabled / interior / intro always block redirect
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(true, true, false, false, false, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(true, true, false, true, true, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(true, true, false, true, false, true), Is.False);

    // Vanilla HaveLogoutPoint triggers logout redirect regardless of respawn flag
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(true, false, false, true, false, false), Is.True);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(true, false, true, true, false, false), Is.True);

    // Stored DynamicLocations logout key triggers redirect on login even when vanilla HaveLogoutPoint is false
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(false, true, false, true, false, false), Is.True);
    // ...but NOT on death respawn
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(false, true, true, true, false, false), Is.False);

    // Neither flag set -> false
    Assert.That(DynamicLocationsPatches.ShouldRedirectToLogout(false, false, false, true, false, false), Is.False);
  }

  [Test]
  public void DynamicLocationsPatches_ShouldRedirectToSpawn_RequiresDeathAndStoredKey()
  {
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(false, true, true, true, false), Is.True);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(false, false, true, true, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(false, true, false, true, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(true, true, true, true, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(false, true, true, false, false), Is.False);
    Assert.That(DynamicLocationsPatches.ShouldRedirectToSpawn(false, true, true, true, true), Is.False);
  }

  [Test]
  public void DynamicLoginIntegration_ClampMovementTimeoutMs_RespectsBounds()
  {
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(0), Is.EqualTo(5000));
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(1999), Is.EqualTo(5000));
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(2000), Is.EqualTo(2000));
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(12500), Is.EqualTo(12500));
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(20000), Is.EqualTo(20000));
    Assert.That(DynamicLoginIntegration.ClampMovementTimeoutMs(20001), Is.EqualTo(5000));
  }

  [Test]
  public void DynamicLoginIntegration_IsPrefabHashMatch_ChecksNonZeroEquality()
  {
    var hash = IntegrationConfig.ComputePrefabHash(PrefabNames.WaterVehicleShip);
    Assert.That(DynamicLoginIntegration.IsPrefabHashMatch(hash, hash), Is.True);
    Assert.That(DynamicLoginIntegration.IsPrefabHashMatch(hash, 0), Is.False);
    Assert.That(DynamicLoginIntegration.IsPrefabHashMatch(0, 0), Is.False);
    Assert.That(DynamicLoginIntegration.IsPrefabHashMatch(hash, hash + 1), Is.False);

    var config = new IntegrationConfig("test.guid", "TestPlugin", "1.0.0", PrefabNames.WaterVehicleShip)
    {
      MovementTimeout = 8000
    };
    var integration = new TestLoginIntegration(config);
    Assert.That(integration.MovementTimeoutMs, Is.EqualTo(8000));
    Assert.That(integration.OnLoginMatchZdoPrefab(null!), Is.False);
  }

  [Test]
  public void IsSupportedVehiclePrefabHash_MatchesAllVehicleTypes()
  {
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(IntegrationConfig.ComputePrefabHash(PrefabNames.WaterVehicleShip)), Is.True);
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(IntegrationConfig.ComputePrefabHash(PrefabNames.LandVehicle)), Is.True);
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(IntegrationConfig.ComputePrefabHash(PrefabNames.RailVehicle)), Is.True);
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(IntegrationConfig.ComputePrefabHash(PrefabNames.AirVehicle)), Is.True);
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(0), Is.False);
    Assert.That(DynamicLocationsLoginCore.IsSupportedVehiclePrefabHash(IntegrationConfig.ComputePrefabHash("WoodFloor")), Is.False);
  }

  [Test]
  public void SelectTargetBedIndex_PrefersOwnedBedOrFallsBackToFirst()
  {
    Assert.That(DynamicLocationsLoginCore.SelectTargetBedIndex(null!), Is.EqualTo(-1));
    Assert.That(DynamicLocationsLoginCore.SelectTargetBedIndex(new List<bool>()), Is.EqualTo(-1));
    Assert.That(DynamicLocationsLoginCore.SelectTargetBedIndex(new[] { false, false }), Is.EqualTo(0));
    Assert.That(DynamicLocationsLoginCore.SelectTargetBedIndex(new[] { false, true, true }), Is.EqualTo(1));
  }

  private static ZDO CreateZdoWithPrefab(int prefabHash)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
      .SetValue(zdo, prefabHash);
    return zdo;
  }

  private static Quaternion YawQuaternion(float yawDegrees)
  {
    var halfRad = yawDegrees * 0.5f * Mathf.Deg2Rad;
    return new Quaternion(0f, Mathf.Sin(halfRad), 0f, Mathf.Cos(halfRad));
  }

  [Test]
  public void ResolveBedWorldPosition_PrefersLiveTransform_AndRotatesFallbackLocalOffset()
  {
    var liveBedPos = new Vector3(100f, 35f, -200f);
    var vehiclePos = new Vector3(95f, 30f, -205f);
    var vehicleRot = YawQuaternion(90f);
    var localOffset = new Vector3(2f, 1f, 0f);

    var liveResult = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      liveBedPos,
      vehiclePos,
      vehicleRot,
      localOffset);
    Assert.That(liveResult, Is.EqualTo(liveBedPos + Vector3.up * 1.5f));

    // Fallback rotates localOffset (2, 1, 0) by +90 deg Y -> (0, 1, -2) around vehiclePos
    var fallbackResult = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      null,
      vehiclePos,
      vehicleRot,
      localOffset);
    var expectedFallback = vehiclePos + (vehicleRot * localOffset) + Vector3.up * 1.5f;
    Assert.That(Vector3.Distance(fallbackResult, expectedFallback), Is.LessThan(0.001f));

    // Fallback with no local offset and NaN height uses default height at vehicle origin
    var noOffsetResult = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      new Vector3(float.NaN, 0f, 0f),
      vehiclePos,
      vehicleRot,
      null,
      float.NaN);
    Assert.That(noOffsetResult, Is.EqualTo(vehiclePos + Vector3.up * 1.5f));

    var nanVehicleResult = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      null,
      new Vector3(float.PositiveInfinity, 0f, 0f),
      Quaternion.identity,
      null,
      2f);
    Assert.That(nanVehicleResult, Is.EqualTo(Vector3.up * 2f));

    // Rail login must not trust a stale live bed transform. Resolve the bed from
    // the live rail vehicle pose plus the persisted rotated local offset.
    var staleBedPos = new Vector3(1000f, 100f, 1000f);
    var railResult = DynamicLocationsLoginCore.ResolveBedWorldPosition(
      staleBedPos,
      vehiclePos,
      vehicleRot,
      localOffset,
      preferVehicleLocalOffset: true);
    var expectedRailResult = vehiclePos + (vehicleRot * localOffset) + Vector3.up * 1.5f;
    Assert.That(Vector3.Distance(railResult, expectedRailResult), Is.LessThan(0.001f));
  }

  [Test]
  public void ComputeInitialTeleportPosition_AppliesRotatedOffsetAndHeight()
  {
    var zdoPos = new Vector3(500f, 30f, -400f);
    var zdoRot = YawQuaternion(90f);
    var localOffset = new Vector3(0f, 2f, 5f);

    var pos = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(zdoPos, zdoRot, localOffset, 1.5f);
    var expected = zdoPos + (zdoRot * localOffset) + Vector3.up * 1.5f;

    Assert.That(Vector3.Distance(pos, expected), Is.LessThan(0.001f));

    var fallback = PlayerSpawnPositionCore.ComputeInitialTeleportPosition(
      new Vector3(float.NaN, 0f, 0f),
      Quaternion.identity,
      new Vector3(float.PositiveInfinity, 0f, 0f),
      float.NaN);
    Assert.That(fallback, Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void SyncPlayerPositionAndReference_UpdatesReferenceUnparentsBodyZdoAndClearsTeleport()
  {
    var host = Substitute.For<IPlayerSpawnHost>();
    host.HasPlayer.Returns(true);
    var targetPos = new Vector3(120f, 32f, -80f);
    var targetRot = YawQuaternion(45f);

    var ok = DynamicLocationsLoginCore.ApplyFinalVehiclePlacement(host, targetPos, targetRot);

    Assert.That(ok, Is.True);
    Received.InOrder(() =>
    {
      host.SetReferencePosition(targetPos);
      host.UnparentPlayer();
      host.SetPlayerPhysicsPosition(targetPos, targetRot);
      host.SetPlayerZdoPosition(targetPos);
      host.ClearPlayerTeleporting();
    });
  }

  [Test]
  public void SyncPlayerPositionAndReference_RejectsMissingPlayerOrNonFinitePosition()
  {
    var missingPlayerHost = Substitute.For<IPlayerSpawnHost>();
    missingPlayerHost.HasPlayer.Returns(false);

    Assert.That(
      PlayerSpawnPositionCore.SyncPlayerPositionAndReference(missingPlayerHost, Vector3.one, Quaternion.identity),
      Is.False);

    var validHost = Substitute.For<IPlayerSpawnHost>();
    validHost.HasPlayer.Returns(true);
    Assert.That(
      PlayerSpawnPositionCore.SyncPlayerPositionAndReference(validHost, new Vector3(float.NaN, 0f, 0f), Quaternion.identity),
      Is.False);

    Assert.That(
      PlayerSpawnPositionCore.SyncPlayerPositionAndReference(null!, Vector3.zero, Quaternion.identity),
      Is.False);

    validHost.DidNotReceive().SetReferencePosition(Arg.Any<Vector3>());
  }

  [Test]
  public void SyncPlayerPositionAndReference_CanSkipClearTeleportingAndUnparent()
  {
    var host = Substitute.For<IPlayerSpawnHost>();
    host.HasPlayer.Returns(true);
    var targetPos = new Vector3(10f, 20f, 30f);

    var ok = PlayerSpawnPositionCore.SyncPlayerPositionAndReference(
      host,
      targetPos,
      Quaternion.identity,
      clearTeleporting: false,
      unparent: false);

    Assert.That(ok, Is.True);
    host.DidNotReceive().UnparentPlayer();
    host.DidNotReceive().ClearPlayerTeleporting();
    host.Received(1).SetReferencePosition(targetPos);
    host.Received(1).SetPlayerPhysicsPosition(targetPos, Quaternion.identity);
    host.Received(1).SetPlayerZdoPosition(targetPos);
  }

  [Test]
  public void RecoverFromFailedTeleport_ClearsTeleportingAndSyncsCurrentPosition()
  {
    var host = Substitute.For<IPlayerSpawnHost>();
    host.HasPlayer.Returns(true);
    var currentPos = new Vector3(42f, 15f, -99f);
    host.PlayerPosition.Returns(currentPos);

    PlayerSpawnPositionCore.RecoverFromFailedTeleport(host);

    host.Received(1).ClearPlayerTeleporting();
    host.Received(1).SetReferencePosition(currentPos);
    host.Received(1).SetPlayerZdoPosition(currentPos);
  }

  [Test]
  public void RecoverFromFailedTeleport_GuardsNullMissingPlayerAndNonFinitePosition()
  {
    PlayerSpawnPositionCore.RecoverFromFailedTeleport(null!);

    var noPlayerHost = Substitute.For<IPlayerSpawnHost>();
    noPlayerHost.HasPlayer.Returns(false);
    PlayerSpawnPositionCore.RecoverFromFailedTeleport(noPlayerHost);
    noPlayerHost.DidNotReceive().ClearPlayerTeleporting();

    var nanHost = Substitute.For<IPlayerSpawnHost>();
    nanHost.HasPlayer.Returns(true);
    nanHost.PlayerPosition.Returns(new Vector3(0f, float.NegativeInfinity, 0f));
    PlayerSpawnPositionCore.RecoverFromFailedTeleport(nanHost);
    nanHost.Received(1).ClearPlayerTeleporting();
    nanHost.DidNotReceive().SetReferencePosition(Arg.Any<Vector3>());
  }

  [Test]
  public void ReferencePositionRetentionCore_PreservesOriginDuringWindow_AndExpiresCleanly()
  {
    ReferencePositionRetentionCore.ClearRetention();
    Assert.That(ReferencePositionRetentionCore.IsRetentionActive(0f), Is.False);
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(Vector3.zero, 0f), Is.False);

    var origin = new Vector3(100f, 30f, -200f);
    var targetId = new ZDOID(1234L, 56u);

    ReferencePositionRetentionCore.BeginRetention(origin, targetId, 10f, 15f);

    Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.True);
    Assert.That(ReferencePositionRetentionCore.TargetZdoId, Is.EqualTo(targetId));
    Assert.That(ReferencePositionRetentionCore.IsRetentionActive(15f), Is.True);

    // Point within default 128m radius is preserved
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(origin + new Vector3(50f, 0f, 50f), 15f), Is.True);
    // Point outside radius is not preserved
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(origin + new Vector3(200f, 0f, 0f), 15f), Is.False);
    // Non-finite point is not preserved
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(new Vector3(float.NaN, 0f, 0f), 15f), Is.False);

    // Invalid radius falls back to default 128m
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(origin + new Vector3(10f, 0f, 0f), 15f, float.NaN), Is.True);
    Assert.That(ReferencePositionRetentionCore.ShouldPreservePosition(origin + new Vector3(10f, 0f, 0f), 15f, -5f), Is.True);

    // Past expiry (10 + 15 = 25) auto-clears retention
    Assert.That(ReferencePositionRetentionCore.IsRetentionActive(25.1f), Is.False);
    Assert.That(ReferencePositionRetentionCore.IsRetaining, Is.False);
    Assert.That(ReferencePositionRetentionCore.TargetZdoId, Is.EqualTo(ZDOID.None));
  }

  [Test]
  public void ReferencePositionRetentionCore_SanitizesNonFiniteOriginAndInvalidDuration()
  {
    var targetId = new ZDOID(99L, 1u);
    ReferencePositionRetentionCore.BeginRetention(new Vector3(float.PositiveInfinity, 0f, 0f), targetId, 5f, -1f);

    Assert.That(ReferencePositionRetentionCore.RetainedOriginPosition, Is.EqualTo(Vector3.zero));
    Assert.That(ReferencePositionRetentionCore.RetentionExpiresAt, Is.EqualTo(5f + ReferencePositionRetentionCore.DefaultRetentionDurationSeconds));
    Assert.That(ReferencePositionRetentionCore.IsRetentionActive(19f), Is.True);
  }
}
