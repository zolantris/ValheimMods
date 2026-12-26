using PowerSystem.Components;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using ValheimVehicles.SharedScripts.RailSystem;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerBridgesAndDebugRegistryTests
{
  [SetUp]
  public void SetUp()
  {
    PowerServiceRegistry.Reset();
    PowerNetworkDebugRegistry.Reset();
    PowerConsumerBridge.Instances.Clear();
    PowerStorageBridge.Instances.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    PowerServiceRegistry.Reset();
    PowerNetworkDebugRegistry.Reset();
    PowerConsumerBridge.Instances.Clear();
    PowerStorageBridge.Instances.Clear();
  }

  [Test]
  public void PowerNetworkDebugRegistry_OrdersProvidersHandlesExceptionsAndResets()
  {
    Assert.Throws<ArgumentException>(() => PowerNetworkDebugRegistry.RegisterProvider("  ", _ => "x"));
    Assert.Throws<ArgumentNullException>(() => PowerNetworkDebugRegistry.RegisterProvider("a", null!));
    Assert.That(PowerNetworkDebugRegistry.UnregisterProvider(" "), Is.False);

    PowerNetworkDebugRegistry.RegisterProvider("zeta", id => $"zeta:{id}");
    PowerNetworkDebugRegistry.RegisterProvider("boom", _ => throw new InvalidOperationException("boom"));
    PowerNetworkDebugRegistry.RegisterProvider("alpha", id => $"alpha:{id}");
    PowerNetworkDebugRegistry.RegisterProvider("empty", _ => string.Empty);

    Assert.That(PowerNetworkDebugRegistry.ProviderCount, Is.EqualTo(4));

    var sb = new StringBuilder();
    PowerNetworkDebugRegistry.AppendDebugLines(string.Empty, sb);
    PowerNetworkDebugRegistry.AppendDebugLines("net_1", null!);
    Assert.That(sb.Length, Is.EqualTo(0));

    PowerNetworkDebugRegistry.AppendDebugLines("net_1", sb);
    var output = sb.ToString();
    Assert.That(output, Does.Contain("alpha:net_1"));
    Assert.That(output, Does.Contain("zeta:net_1"));
    Assert.That(output.IndexOf("alpha:net_1", StringComparison.Ordinal),
      Is.LessThan(output.IndexOf("zeta:net_1", StringComparison.Ordinal)));

    Assert.That(PowerNetworkDebugRegistry.UnregisterProvider("boom"), Is.True);
    Assert.That(PowerNetworkDebugRegistry.UnregisterProvider("boom"), Is.False);
    PowerNetworkDebugRegistry.Reset();
    Assert.That(PowerNetworkDebugRegistry.ProviderCount, Is.EqualTo(0));
  }

  [Test]
  public void RailPowerDebugProvider_FormatsChargingCarsAndLinkedStationSummary()
  {
    Assert.That(RailPowerDebugProvider.FormatRailNetworkDebug("", null), Is.Null);
    var sim = new RailNetworkSimulationCore();
    Assert.That(RailPowerDebugProvider.FormatRailNetworkDebug("net_a", sim), Is.Null);

    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData
    {
      StationId = "st_1",
      Name = "North Depot",
      Position = Vector3.zero,
      PowerNetworkId = "net_a"
    }, out _), Is.True);
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData
    {
      StationId = "st_other",
      Name = "Other Depot",
      Position = Vector3.right * 20f,
      PowerNetworkId = "net_b"
    }, out _), Is.True);

    // Linked station with 0 charging cars
    var summary = RailPowerDebugProvider.FormatRailNetworkDebug("net_a", sim);
    Assert.That(summary, Is.EqualTo("Rail Stations Linked: 1 (0 cars charging)"));

    // Add docked car needing charge
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_1",
      Name = "Express",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st_1",
      OnboardEitr = 10f,
      OnboardEitrCapacity = 50f
    });
    // Add docked full car (ignored) and non-docked car (ignored)
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_full",
      Name = "FullCar",
      Status = RailCarStatus.Docked,
      CurrentStationId = "st_1",
      OnboardEitr = 50f,
      OnboardEitrCapacity = 50f
    });
    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car_moving",
      Name = "MovingCar",
      Status = RailCarStatus.Moving,
      CurrentStationId = "st_1",
      OnboardEitr = 0f,
      OnboardEitrCapacity = 50f
    });

    var charging = RailPowerDebugProvider.FormatRailNetworkDebug("net_a", sim);
    Assert.That(charging, Does.Contain("Charging Rail Car 'Express' at North Depot: 10.0/50"));
    Assert.That(charging, Does.Not.Contain("FullCar"));
    Assert.That(charging, Does.Not.Contain("MovingCar"));

    RailPowerDebugProvider.Register();
    var sb = new StringBuilder();
    PowerNetworkDebugRegistry.AppendDebugLines("net_a", sb);
    Assert.That(RailPowerDebugProvider.Unregister(), Is.True);
  }

  [Test]
  public void PowerConsumerBridge_IsPowerDenied_RegressionAndLifecycle()
  {
    using var harness = new UnityTestHarness();
    var go = new GameObject("ConsumerBridgeTest");
    go.SetActive(false);
    var logic = go.AddComponent<PowerConsumerComponent>();
    var bridge = go.AddComponent<PowerConsumerBridge>();

    var data = new PowerConsumerData();
    data.NetworkId = "net_cb";
    data.IsDemanding = true;
    data.CanRunConsumerForDeltaTime = _ => false;

    bridge.Data = data;
    bridge.SetData(data);

    // Free-energy fallback when PowerSystem is inactive -> NEVER denied
    Assert.That(bridge.IsPowerDenied, Is.False);

    // Active PowerSystem -> denied when CanRunConsumerForDeltaTime returns false (regression for missing '!' bug)
    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);
    PowerServiceRegistry.Register(mockService);

    Assert.That(bridge.IsPowerDenied, Is.True);
    data.CanRunConsumerForDeltaTime = _ => true;
    Assert.That(bridge.IsPowerDenied, Is.False);

    // Accessors & lifecycle
    Assert.That(bridge.NetworkId, Is.EqualTo("net_cb"));
    Assert.That(bridge.IsDemanding, Is.True);
    Assert.That(bridge.Position, Is.EqualTo(go.transform.position));
    Assert.That(bridge.ConnectorPoint, Is.EqualTo(go.transform.position));
    _ = bridge.IsActive;

    bridge.OnEnable();
    Assert.That(PowerConsumerBridge.Instances, Contains.Item(bridge));
    bridge.OnEnable();
    Assert.That(PowerConsumerBridge.Instances, Has.Count.EqualTo(1));
    bridge.OnDisable();
    Assert.That(PowerConsumerBridge.Instances, Is.Empty);

    typeof(PowerConsumerBridge).GetMethod("RegisterDefaultRPCs", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(bridge, null);
  }

  [Test]
  public void PowerStorageBridge_HoverUsesPowerNetworkDebugRegistryAndLifecycle()
  {
    using var harness = new UnityTestHarness();
    var go = new GameObject("StorageBridgeTest");
    go.SetActive(false);
    var logic = go.AddComponent<PowerStorageComponent>();
    var bridge = go.AddComponent<PowerStorageBridge>();

    var data = new PowerStorageData
    {
      NetworkId = "net_sb",
      Energy = 25f,
      EnergyCapacity = 100f
    };
    bridge.Data = data;
    bridge.SetData(data);

    bridge.OnEnable();
    Assert.That(PowerStorageBridge.Instances, Contains.Item(bridge));
    bridge.OnEnable();
    Assert.That(PowerStorageBridge.Instances, Has.Count.EqualTo(1));

    Assert.That(bridge.GetHoverName(), Is.EqualTo("Eitr Power Storage"));
    Assert.That(bridge.GetHoverOffset(), Is.EqualTo(0f));
    Assert.That(bridge.UseItem(null!, null!), Is.False);
    Assert.That(bridge.Interact(null!, hold: true, alt: false), Is.False);
    Assert.That(bridge.GetHoverText(), Does.Contain("25.0 / 100"));
    Assert.That(bridge.GetHoverText(), Does.Not.Contain("CUSTOM_DEBUG_LINE"));

    PowerNetworkDebugRegistry.RegisterProvider("test-addon", id => $"CUSTOM_DEBUG_LINE:{id}");
    Assert.That(bridge.Interact(null!, hold: false, alt: false), Is.True);
    var debugHover = bridge.GetHoverText();
    Assert.That(debugHover, Does.Contain("CUSTOM_DEBUG_LINE:net_sb"));

    Assert.That(bridge.NetworkId, Is.EqualTo("net_sb"));
    Assert.That(bridge.Position, Is.EqualTo(logic.Position));
    Assert.That(bridge.ConnectorPoint, Is.EqualTo(logic.ConnectorPoint));
    _ = bridge.IsActive;
    _ = bridge.IsCharging;

    // SetNetworkId safely returns when no valid ZNetView is attached
    bridge.SetNetworkId("ignored");

    bridge.OnDisable();
    Assert.That(PowerStorageBridge.Instances, Is.Empty);

    typeof(PowerStorageBridge).GetMethod("RegisterDefaultRPCs", BindingFlags.Instance | BindingFlags.NonPublic)!
      .Invoke(bridge, null);
  }
}
