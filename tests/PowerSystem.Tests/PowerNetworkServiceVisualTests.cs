using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using PowerSystem.Compute;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using UnityEngine;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerNetworkServiceVisualTests
{
  private Action<IReadOnlyList<PowerTransferVisualEvent>, float> _prevTransferDispatch = null!;
  private Action<Vector3, Vector3, bool, Vector3, Vector3, float> _prevDirectDispatch = null!;
  private object? _prevZdoMan;
  private object? _prevZNet;
  private Dictionary<ZDOID, ZDO>? _zdoObjectsById;

  private static readonly FieldInfo? ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNet).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManClientChangeQueueField =
    typeof(ZDOMan).GetField("m_clientChangeQueue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManSessionIdField =
    typeof(ZDOMan).GetField("m_sessionID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private readonly List<PowerTransferVisualEvent> _emittedTransfers = new();
  private readonly List<(Vector3 From, Vector3 To, bool IsCharging, Vector3 StartDir, Vector3 EndDir, float Range)> _emittedDirectBeams = new();

  [SetUp]
  public void SetUp()
  {
    if (ZNetInstanceField != null)
    {
      _prevZNet = ZNetInstanceField.GetValue(null);
      var znet = RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(znet, new IntPtr(1));
      ZNetInstanceField.SetValue(null, znet);
    }

    if (ZdoManInstanceField != null)
    {
      _prevZdoMan = ZdoManInstanceField.GetValue(null);
      var zdoMan = RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      _zdoObjectsById = new Dictionary<ZDOID, ZDO>();
      ZdoManObjectsByIdField?.SetValue(zdoMan, _zdoObjectsById);
      ZdoManClientChangeQueueField?.SetValue(zdoMan, new HashSet<ZDOID>());
      ZdoManSessionIdField?.SetValue(zdoMan, 100L);
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    _prevTransferDispatch = PowerNetworkService.DispatchTransferVisualEvents;
    _prevDirectDispatch = PowerNetworkService.DispatchDirectTransferBeam;
    _emittedTransfers.Clear();
    _emittedDirectBeams.Clear();

    PowerNetworkService.DispatchTransferVisualEvents = (events, _) =>
    {
      if (events != null) _emittedTransfers.AddRange(events);
    };
    PowerNetworkService.DispatchDirectTransferBeam = (from, to, isCharging, startDir, endDir, range) =>
    {
      _emittedDirectBeams.Add((from, to, isCharging, startDir, endDir, range));
    };

    PowerSystemClusterManager._networks.Clear();
    PowerSystemClusterManager._cachedSimulateData.Clear();
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._storages.Clear();
    PowerSystemRegistry._sources.Clear();
    PowerSystemRegistry._conduits.Clear();
    PowerSystemRegistry._consumers.Clear();
    PowerSystemRegistry._pylons.Clear();
  }

  [TearDown]
  public void TearDown()
  {
    if (ZNetInstanceField != null)
    {
      ZNetInstanceField.SetValue(null, _prevZNet);
    }

    if (ZdoManInstanceField != null)
    {
      ZdoManInstanceField.SetValue(null, _prevZdoMan);
    }

    PowerNetworkService.DispatchTransferVisualEvents = _prevTransferDispatch;
    PowerNetworkService.DispatchDirectTransferBeam = _prevDirectDispatch;

    PowerSystemClusterManager._networks.Clear();
    PowerSystemClusterManager._cachedSimulateData.Clear();
    PowerSystemRegistry._byZdoId.Clear();
    PowerSystemRegistry._byData.Clear();
    PowerSystemRegistry._storages.Clear();
    PowerSystemRegistry._sources.Clear();
    PowerSystemRegistry._conduits.Clear();
    PowerSystemRegistry._consumers.Clear();
    PowerSystemRegistry._pylons.Clear();
  }

  private ZDO CreateZdo(uint id, Vector3 pos, int parentVehicleId = 0)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(100L, id);
    ZdoPositionField.SetValue(zdo, pos);
    _zdoObjectsById?.Add(zdo.m_uid, zdo);
    if (parentVehicleId != 0)
    {
      zdo.Set(PowerZdoVars.MBParentIdHash, parentVehicleId);
    }

    return zdo;
  }

  [Test]
  public void EmitNodePowerTransferVisual_IgnoresInvalidOrZeroEnergy()
  {
    var top = new Vector3(0f, 2f, 0f);
    var bottom = new Vector3(0f, 0.2f, 0f);

    PowerNetworkService.Instance.EmitNodePowerTransferVisual("net-1", 0, top, bottom, 16f, 0f);
    PowerNetworkService.Instance.EmitNodePowerTransferVisual("net-1", 0, top, bottom, 16f, -5f);
    PowerNetworkService.Instance.EmitNodePowerTransferVisual("net-1", 0, top, bottom, 16f, float.NaN);
    PowerNetworkService.Instance.EmitNodePowerTransferVisual("net-1", 0, top, bottom, 16f, float.PositiveInfinity);

    Assert.That(_emittedTransfers, Is.Empty);
    Assert.That(_emittedDirectBeams, Is.Empty);
  }

  [Test]
  public void EmitNodePowerTransferVisual_PrefersInRangePylonOverCloserStorage_AndEmitsDownwardBolt()
  {
    const string networkId = "net-pylon-first";
    var beaconTop = new Vector3(0f, 2.2f, 0f);
    var beaconBottom = new Vector3(0f, 0.3f, 0f);

    var storageZdo = CreateZdo(10, new Vector3(2f, 0f, 0f));
    var pylonZdo = CreateZdo(11, new Vector3(10f, 0f, 0f));

    var storageData = new PowerStorageData(storageZdo) { Energy = 100f, EnergyCapacity = 200f };
    var pylonData = new PowerPylonData(pylonZdo) { ConnectionRange = 20f };

    PowerSystemRegistry.Register(storageZdo, storageData);
    PowerSystemRegistry.Register(pylonZdo, pylonData);
    PowerSystemClusterManager._networks[networkId] = new List<ZDO> { storageZdo, pylonZdo };
    var simData = new PowerSimulationData();
    simData.Storages.Add(storageData);
    simData.Pylons.Add(pylonData);
    PowerSystemClusterManager._cachedSimulateData[networkId] = simData;

    PowerNetworkService.Instance.EmitNodePowerTransferVisual(networkId, 0, beaconTop, beaconBottom, 16f, 12.5f);

    Assert.That(_emittedTransfers, Has.Count.EqualTo(1));
    Assert.That(_emittedTransfers[0].FromPosition, Is.EqualTo(pylonZdo.GetPosition()));
    Assert.That(_emittedTransfers[0].ToPosition, Is.EqualTo(beaconTop));
    Assert.That(_emittedTransfers[0].IsChargingVehicle, Is.True);
    Assert.That(_emittedTransfers[0].EnergyTransferred, Is.EqualTo(12.5f).Within(0.001f));

    Assert.That(_emittedDirectBeams, Has.Count.EqualTo(1));
    Assert.That(_emittedDirectBeams[0].From, Is.EqualTo(beaconTop));
    Assert.That(_emittedDirectBeams[0].To, Is.EqualTo(beaconBottom));
    Assert.That(_emittedDirectBeams[0].StartDir, Is.EqualTo(Vector3.down));
    Assert.That(_emittedDirectBeams[0].EndDir, Is.EqualTo(Vector3.down));
  }

  [Test]
  public void EmitNodePowerTransferVisual_FallsBackToNearestStorage_WhenNoPylonInRange()
  {
    const string networkId = "net-storage-fallback";
    var beaconTop = new Vector3(0f, 2.2f, 0f);
    var beaconBottom = new Vector3(0f, 0.3f, 0f);

    var storageZdo = CreateZdo(20, new Vector3(4f, 0f, 0f));
    var farPylonZdo = CreateZdo(21, new Vector3(120f, 0f, 0f));

    var storageData = new PowerStorageData(storageZdo) { Energy = 80f, EnergyCapacity = 150f };
    var farPylonData = new PowerPylonData(farPylonZdo) { ConnectionRange = 10f };

    PowerSystemRegistry.Register(storageZdo, storageData);
    PowerSystemRegistry.Register(farPylonZdo, farPylonData);
    PowerSystemClusterManager._networks[networkId] = new List<ZDO> { storageZdo, farPylonZdo };
    var simData = new PowerSimulationData();
    simData.Storages.Add(storageData);
    simData.Pylons.Add(farPylonData);
    PowerSystemClusterManager._cachedSimulateData[networkId] = simData;

    PowerNetworkService.Instance.EmitNodePowerTransferVisual(networkId, 0, beaconTop, beaconBottom, 16f, 8f);

    Assert.That(_emittedTransfers, Has.Count.EqualTo(1));
    Assert.That(_emittedTransfers[0].FromPosition, Is.EqualTo(storageZdo.GetPosition()));
    Assert.That(_emittedTransfers[0].ToPosition, Is.EqualTo(beaconTop));
    Assert.That(_emittedDirectBeams, Has.Count.EqualTo(1));
  }

  [Test]
  public void EmitNodePowerTransferVisual_VehicleOnboardStorageFallback_AndRegistryPylonLookup()
  {
    const int vehicleId = 99;
    var beaconTop = new Vector3(0f, 2f, 0f);
    var beaconBottom = new Vector3(0f, 2f, 0f); // identical => skip downward bolt

    var onboardStorageZdo = CreateZdo(30, new Vector3(3f, 0f, 1f), parentVehicleId: vehicleId);
    var otherVehicleStorageZdo = CreateZdo(31, new Vector3(1f, 0f, 0f), parentVehicleId: 777);
    var pylonZdo = CreateZdo(32, new Vector3(200f, 0f, 0f));

    PowerSystemRegistry.Register(onboardStorageZdo, new PowerStorageData(onboardStorageZdo) { Energy = 50f });
    PowerSystemRegistry.Register(otherVehicleStorageZdo, new PowerStorageData(otherVehicleStorageZdo) { Energy = 50f });
    PowerSystemRegistry.Register(pylonZdo, new PowerPylonData(pylonZdo) { ConnectionRange = 10f });

    Assert.That(PowerSystemRegistry.GetAllPylons(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerPylonData>(), Has.Count.EqualTo(1));

    PowerNetworkService.Instance.EmitNodePowerTransferVisual(string.Empty, vehicleId, beaconTop, beaconBottom, 16f, 5f);

    Assert.That(_emittedTransfers, Has.Count.EqualTo(1));
    Assert.That(_emittedTransfers[0].FromPosition, Is.EqualTo(onboardStorageZdo.GetPosition()));
    Assert.That(_emittedDirectBeams, Is.Empty);
  }
}
