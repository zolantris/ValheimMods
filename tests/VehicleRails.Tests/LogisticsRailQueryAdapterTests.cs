using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.SharedScripts.RailSystem;
using ZdoWatcher;
using Zolantris.ModUtils.Interfaces;

namespace ValheimVehicles.Tests.RailSystem;

[TestFixture]
[NonParallelizable]
public class LogisticsRailQueryAdapterTests
{
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _previousZdoMan;

  [SetUp]
  public void SetUp()
  {
    LogisticsBridgeRegistry.Reset();
    _previousZdoMan = ZdoManInstanceField.GetValue(null);
  }

  [TearDown]
  public void TearDown()
  {
    _activeObjectsById = null;
    LogisticsBridgeRegistry.Reset();
    ZdoManInstanceField.SetValue(null, _previousZdoMan);
  }

  [Test]
  public void Queries_ReturnDefaultWhenLogisticsInactiveOrEntitiesMissing()
  {
    var sim = new RailNetworkSimulationCore();
    var adapter = new LogisticsRailQueryAdapter(sim);

    Assert.That(adapter.IsLogisticsAvailable, Is.False);
    Assert.That(adapter.QueryStationSupply("st1", "default", "Wood").AvailableCount, Is.EqualTo(0));
    Assert.That(adapter.QueryStationDemand("st1", "default", "Wood").UnmetDemandCount, Is.EqualTo(0));
    Assert.That(adapter.QueryCarCargo("car1", "default", "Wood").TotalCapacity, Is.EqualTo(0));

    var mock = Substitute.For<ILogisticsBridge>();
    mock.IsLogisticsActive.Returns(true);
    LogisticsBridgeRegistry.Register(mock);

    Assert.That(adapter.IsLogisticsAvailable, Is.True);
    Assert.That(adapter.QueryStationSupply("missing", "default", "Wood").AvailableCount, Is.EqualTo(0));
    Assert.That(adapter.QueryStationDemand("missing", "default", "Wood").UnmetDemandCount, Is.EqualTo(0));
    Assert.That(adapter.QueryCarCargo("missing", "default", "Wood").TotalCapacity, Is.EqualTo(0));
  }

  [Test]
  public void Queries_DelegateStationAndCarQueriesToLogisticsBridgeRegistry()
  {
    var sim = new RailNetworkSimulationCore();
    var stationPos = new Vector3(12f, 3f, -4f);
    Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData
    {
      StationId = "st1",
      Name = "Alpha",
      Position = stationPos
    }, out _), Is.True);

    sim.RegisterOrUpdateCar(new RailCarState
    {
      CarId = "car1",
      Name = "Train 1",
      ZdoUserId = 10L,
      ZdoId = 0u
    });

    var mock = Substitute.For<ILogisticsBridge>();
    mock.IsLogisticsActive.Returns(true);
    mock.QueryStationSupply(stationPos, "iron", "Iron", 30f).Returns(new LogisticsRailQuerySummary
    {
      AvailableCount = 42,
      TotalCapacity = 100,
      FillRatio = 0.5f,
      HasActiveTransfer = true
    });
    mock.QueryStationDemand(stationPos, "iron", "Iron", 30f).Returns(new LogisticsRailQuerySummary
    {
      UnmetDemandCount = 18
    });
    LogisticsBridgeRegistry.Register(mock);

    var adapter = new LogisticsRailQueryAdapter(sim);

    var supply = adapter.QueryStationSupply("st1", "iron", "Iron");
    Assert.That(supply.AvailableCount, Is.EqualTo(42));
    Assert.That(supply.TotalCapacity, Is.EqualTo(100));
    Assert.That(supply.FillRatio, Is.EqualTo(0.5f));
    Assert.That(supply.HasActiveTransfer, Is.True);

    var demand = adapter.QueryStationDemand("st1", "iron", "Iron");
    Assert.That(demand.UnmetDemandCount, Is.EqualTo(18));

    // Car with ZdoId == 0 returns default
    ZdoManInstanceField.SetValue(null, null);
    Assert.That(adapter.QueryCarCargo("car1", "iron", "Iron").AvailableCount, Is.EqualTo(0));

    // Car with non-zero ZdoId but null ZDOMan returns default
    sim.Cars["car1"].ZdoId = 77u;
    Assert.That(adapter.QueryCarCargo("car1", "iron", "Iron").AvailableCount, Is.EqualTo(0));

    // Car with ZDOMan present but missing ZDO returns default
    var zdoMan = RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
    var objectsById = new Dictionary<ZDOID, ZDO>();
    ZdoManObjectsByIdField.SetValue(zdoMan, objectsById);
    ZdoManInstanceField.SetValue(null, zdoMan);
    Assert.That(adapter.QueryCarCargo("car1", "iron", "Iron").AvailableCount, Is.EqualTo(0));

    // Car with valid ZDO and persistent ID delegates to LogisticsBridgeRegistry.QueryVehicleCargo
    var carUid = new ZDOID(10L, 77u);
    var carZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(carZdo, carUid);
    objectsById[carUid] = carZdo;
    _activeObjectsById = objectsById;

    var harmony = new Harmony($"test.railquery.{Guid.NewGuid():N}");
    var prevWatch = ZdoWatchController.Instance;
    var fakeWatch = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    try
    {
      ZdoWatchController.Instance = fakeWatch;
      harmony.Patch(
        AccessTools.Method(typeof(ZDOMan), nameof(ZDOMan.GetZDO), new[] { typeof(ZDOID) }),
        prefix: new HarmonyMethod(typeof(LogisticsRailQueryAdapterTests), nameof(GetZdoFromObjects)));
      harmony.Patch(
        AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetOrCreatePersistentID), new[] { typeof(ZDO) }),
        prefix: new HarmonyMethod(typeof(LogisticsRailQueryAdapterTests), nameof(ReturnPersistentId)));

      mock.QueryVehicleCargo(555, "iron", "Iron").Returns(new LogisticsRailQuerySummary
      {
        AvailableCount = 33,
        TotalCapacity = 40,
        FillRatio = 0.75f,
        HasActiveTransfer = true
      });

      var cargo = adapter.QueryCarCargo("car1", "iron", "Iron");
      Assert.That(cargo.AvailableCount, Is.EqualTo(33));
      Assert.That(cargo.TotalCapacity, Is.EqualTo(40));
      Assert.That(cargo.FillRatio, Is.EqualTo(0.75f));
      Assert.That(cargo.HasActiveTransfer, Is.True);
    }
    finally
    {
      harmony.UnpatchAll(harmony.Id);
      ZdoWatchController.Instance = prevWatch;
    }
  }

  private static Dictionary<ZDOID, ZDO>? _activeObjectsById;

  private static bool GetZdoFromObjects(ZDOID id, ref ZDO? __result)
  {
    __result = _activeObjectsById != null && _activeObjectsById.TryGetValue(id, out var zdo) ? zdo : null;
    return false;
  }

  private static bool ReturnPersistentId(ref int __result)
  {
    __result = 555;
    return false;
  }
}
