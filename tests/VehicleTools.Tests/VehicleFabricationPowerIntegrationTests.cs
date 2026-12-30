using System;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.Fabrication;
using VehicleTools.Services;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleTools.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleFabricationPowerIntegrationTests
{
  private GameObject? _stationGo;

  [SetUp]
  public void SetUp()
  {
    PowerServiceRegistry.Reset();
    RailServiceRegistry.Reset();
    VehiclePowerConfigBridge.Reset();
  }

  [TearDown]
  public void TearDown()
  {
    PowerServiceRegistry.Reset();
    RailServiceRegistry.Reset();
    VehiclePowerConfigBridge.Reset();
    VehicleStationComponent.ActiveById.Clear();
    if (_stationGo != null)
    {
      UnityEngine.Object.DestroyImmediate(_stationGo);
      _stationGo = null;
    }
  }

  private VehicleStationComponent CreateStation(string stationId, Vector3 position)
  {
    _stationGo = new GameObject($"Station_{stationId}");
    _stationGo.transform.position = position;
    var station = _stationGo.AddComponent<VehicleStationComponent>();
    AccessTools.Field(typeof(VehicleStationComponent), "_stationId")!.SetValue(station, stationId);
    VehicleStationComponent.ActiveById[stationId] = station;
    return station;
  }

  [Test]
  public void StationCoreCharge_GetAndSet_HandlesEmptyAndValidIds()
  {
    Assert.That(VehicleFabricationController.GetStationCoreCharge(""), Is.EqualTo(0f));
    VehicleFabricationController.SetStationCoreCharge("", 50f);

    VehicleFabricationController.SetStationCoreCharge("st-charge-1", 75f);
    Assert.That(VehicleFabricationController.GetStationCoreCharge("st-charge-1"), Is.EqualTo(75f));

    VehicleFabricationController.SetStationCoreCharge("st-charge-1", -20f);
    Assert.That(VehicleFabricationController.GetStationCoreCharge("st-charge-1"), Is.EqualTo(0f));
  }

  [Test]
  public void GetStationPowerNetworkIds_FallsBackToNearestNetworkWithoutRails()
  {
    var stationId = "st-standalone-net";

    var powerService = Substitute.For<IPowerService>();
    var railService = Substitute.For<IRailNetworkService>();
    PowerServiceRegistry.Register(powerService);
    RailServiceRegistry.Register(railService);

    powerService.IsPowerSystemActive.Returns(true);
    powerService.PylonConnectionRange.Returns(25f);
    railService.GetStationConnectedPowerNetworkIds(stationId).Returns(Array.Empty<string>());
    railService.TryGetStationPose(stationId, out Arg.Any<Vector3>(), out Arg.Any<float>())
      .Returns(callInfo =>
      {
        callInfo[1] = new Vector3(10f, 0f, 20f);
        callInfo[2] = 0f;
        return true;
      });
    powerService.TryFindNearestNetwork(Arg.Any<Vector3>(), 25f, out Arg.Any<string>())
      .Returns(callInfo =>
      {
        callInfo[2] = "net-nearest";
        return true;
      });

    var ids = VehicleFabricationController.GetStationPowerNetworkIds(stationId);
    Assert.That(ids, Has.Count.EqualTo(1));
    Assert.That(ids[0], Is.EqualTo("net-nearest"));

    Assert.That(VehicleFabricationController.GetStationPowerNetworkIds(""), Is.Empty);
  }

  [Test]
  public void TryAcquireStationPower_HandlesFreePower_CoreCharge_AndRefund()
  {
    var stationId = "st-acq-core";
    var config = FabricationPowerConfig.Default;
    VehicleFabricationController.SetStationCoreCharge(stationId, 80f);

    // Zero cost -> FreePower
    Assert.That(
      VehicleFabricationController.TryAcquireStationPower(stationId, 0f, config, out var freeRes, out var freeErr),
      Is.True);
    Assert.That(freeRes.Source, Is.EqualTo(StationPowerSource.FreePower));
    Assert.That(freeErr, Is.Empty);
    freeRes.Refund(); // idempotent no-op

    // Core charge deduction + refund
    Assert.That(
      VehicleFabricationController.TryAcquireStationPower(stationId, 50f, config, out var coreRes, out var coreErr),
      Is.True);
    Assert.That(coreRes.Source, Is.EqualTo(StationPowerSource.StationCoreCharge));
    Assert.That(coreErr, Is.Empty);
    Assert.That(VehicleFabricationController.GetStationCoreCharge(stationId), Is.EqualTo(30f).Within(0.01f));

    coreRes.Refund();
    Assert.That(VehicleFabricationController.GetStationCoreCharge(stationId), Is.EqualTo(80f).Within(0.01f));
    coreRes.Refund(); // double refund ignored
    Assert.That(VehicleFabricationController.GetStationCoreCharge(stationId), Is.EqualTo(80f).Within(0.01f));

    // Insufficient charge
    Assert.That(
      VehicleFabricationController.TryAcquireStationPower(stationId, 100f, config, out var failRes, out var failErr),
      Is.False);
    Assert.That(failRes.Source, Is.EqualTo(StationPowerSource.None));
    Assert.That(failErr, Does.Contain("SurtlingCore"));
  }

  [Test]
  public void TryAcquireStationPower_NetworkEitr_ReservesAndRefundsOnFailure()
  {
    var stationId = "st-acq-net";
    var config = FabricationPowerConfig.Default;
    var powerService = Substitute.For<IPowerService>();
    var railService = Substitute.For<IRailNetworkService>();
    PowerServiceRegistry.Register(powerService);
    RailServiceRegistry.Register(railService);

    powerService.IsPowerSystemActive.Returns(true);
    railService.GetStationConnectedPowerNetworkIds(stationId).Returns(new[] { "net-1", "net-2" });
    powerService.GetAvailableNetworkEnergy("net-1").Returns(40f);
    powerService.GetAvailableNetworkEnergy("net-2").Returns(40f);

    var res1 = new PowerEnergyReservation("net-1", 40f, 40f, isFreeEnergy: false);
    var res2 = new PowerEnergyReservation("net-2", 20f, 20f, isFreeEnergy: false);
    powerService.TryReserveNetworkEnergy("net-1", 40f, out Arg.Any<PowerEnergyReservation?>())
      .Returns(ci => { ci[2] = res1; return true; });
    powerService.TryReserveNetworkEnergy("net-2", 20f, out Arg.Any<PowerEnergyReservation?>())
      .Returns(ci => { ci[2] = res2; return true; });

    Assert.That(
      VehicleFabricationController.TryAcquireStationPower(stationId, 60f, config, out var acquired, out _),
      Is.True);
    Assert.That(acquired.Source, Is.EqualTo(StationPowerSource.PowerNetworkEitr));

    acquired.Refund();
    powerService.Received(1).RefundReservation(res1);
    powerService.Received(1).RefundReservation(res2);

    // Partial reservation failure refunds already-reserved chunk
    powerService.ClearReceivedCalls();
    powerService.TryReserveNetworkEnergy("net-2", 20f, out Arg.Any<PowerEnergyReservation?>())
      .Returns(ci => { ci[2] = null; return false; });

    Assert.That(
      VehicleFabricationController.TryAcquireStationPower(stationId, 60f, config, out var failed, out var err),
      Is.False);
    Assert.That(failed.Source, Is.EqualTo(StationPowerSource.None));
    Assert.That(err, Does.Contain("reserve"));
    powerService.Received(1).RefundReservation(res1);
  }

  [Test]
  public void FabricationService_PowerMethods_WorkEndToEnd()
  {
    var service = new FabricationService();
    var stationId = "st-svc-pwr";
    VehicleFabricationController.SetStationCoreCharge(stationId, 50f);

    Assert.That(service.IsSurtlingCorePowerEnabled, Is.True);

    service.GetStationChargeStatus(stationId, out var current, out var max);
    Assert.That(current, Is.EqualTo(50f));
    Assert.That(max, Is.EqualTo(100f));

    service.GetStationChargeStatus("", out var emptyCur, out _);
    Assert.That(emptyCur, Is.EqualTo(0f));

    // Wrong item rejected
    Assert.That(service.TryUseChargeItemOnStation(stationId, "Coal", () => true, null), Is.False);
    Assert.That(service.TryUseChargeItemOnStation("", "SurtlingCore", () => true, null), Is.False);

    // Valid item when full notifies and returns true without consuming
    string? lastMsg = null;
    VehicleFabricationController.SetStationCoreCharge(stationId, 100f);
    var consumed = false;
    Assert.That(
      service.TryUseChargeItemOnStation(stationId, "SurtlingCore", () => { consumed = true; return true; }, m => lastMsg = m),
      Is.True);
    Assert.That(consumed, Is.False);
    Assert.That(lastMsg, Does.Contain("full"));

    // Hover line without PowerSystem
    var hover = service.GetStationPowerHoverLine(stationId);
    Assert.That(hover, Does.Contain("100 / 100"));

    VehicleFabricationController.SetStationCoreCharge(stationId, 50f);
    var hoverPartial = service.GetStationPowerHoverLine(stationId);
    Assert.That(hoverPartial, Does.Contain("50 / 100"));
    Assert.That(hoverPartial, Does.Contain("SurtlingCore"));

    // Hover line with PowerSystem active
    var powerService = Substitute.For<IPowerService>();
    var railService = Substitute.For<IRailNetworkService>();
    PowerServiceRegistry.Register(powerService);
    RailServiceRegistry.Register(railService);
    powerService.IsPowerSystemActive.Returns(true);
    railService.GetStationConnectedPowerNetworkIds(stationId).Returns(new[] { "net-a" });
    powerService.GetAvailableNetworkEnergy("net-a").Returns(120f);
    Assert.That(service.GetStationPowerHoverLine(stationId), Does.Contain("Eitr Network"));

    // Disabled config returns false / empty
    VehiclePowerConfigBridge.StationEnableSurtlingCorePowerProvider = () => false;
    Assert.That(service.IsSurtlingCorePowerEnabled, Is.False);
    Assert.That(service.TryUseChargeItemOnStation(stationId, "SurtlingCore", () => true, null), Is.False);
    Assert.That(service.GetStationPowerHoverLine(stationId), Is.Empty);

    // Destroy hook safe when ZNetScene is absent
    service.OnVehicleStationDestroyed(stationId, Vector3.zero, true);
  }

  [Test]
  public void NoOpFabricationService_PowerMembers_ReturnSafeDefaults()
  {
    var noOp = NoOpFabricationService.Instance;
    Assert.That(noOp.IsSurtlingCorePowerEnabled, Is.False);

    noOp.GetStationChargeStatus("s1", out var cur, out var max);
    Assert.That(cur, Is.EqualTo(0f));
    Assert.That(max, Is.EqualTo(0f));

    Assert.That(noOp.TryUseChargeItemOnStation("s1", "SurtlingCore", () => true, null), Is.False);
    Assert.That(noOp.GetStationPowerHoverLine("s1"), Is.EqualTo(string.Empty));
    Assert.DoesNotThrow(() => noOp.OnVehicleStationDestroyed("s1", Vector3.zero, true));
  }
}
