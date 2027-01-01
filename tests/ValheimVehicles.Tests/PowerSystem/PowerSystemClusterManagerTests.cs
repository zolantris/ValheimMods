using PowerSystem.Config;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations;
using ValheimVehicles.Integrations.PowerSystem;
using PowerSystem.Services;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;
using PowerSystem.Compute;
using ValheimVehicles.Structs;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerSystemClusterManagerTests
{
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo? ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZDOMan).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? ZdoManObjectsByIdField =
    typeof(ZDOMan).GetField("m_objectsByID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

  private static readonly FieldInfo RegistryByZdoIdField =
    typeof(PowerSystemRegistry).GetField("_byZdoId", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistryByDataField =
    typeof(PowerSystemRegistry).GetField("_byData", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistryStoragesField =
    typeof(PowerSystemRegistry).GetField("_storages", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistrySourcesField =
    typeof(PowerSystemRegistry).GetField("_sources", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistryConduitsField =
    typeof(PowerSystemRegistry).GetField("_conduits", BindingFlags.Static | BindingFlags.NonPublic)!;
  private static readonly FieldInfo RegistryConsumersField =
    typeof(PowerSystemRegistry).GetField("_consumers", BindingFlags.Static | BindingFlags.NonPublic)!;

  private readonly List<ZDO> _createdZdos = new();
  private readonly Dictionary<(ZDOID, string), string> _writtenStrings = new();
  private Dictionary<ZDOID, ZDO>? _zdoObjectsById;
  private static uint _nextZdoId = 1000;
  private Action<LogLevel, string>? _previousLogSink;
  private Func<float>? _previousLoggerTimeProvider;
  private Action<ZDO, string, string>? _previousSetZdoString;
  private object? _previousZdoMan;

  [SetUp]
  public void SetUp()
  {
    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _previousLoggerTimeProvider = LoggerProvider.TimeProvider;
    LoggerProvider.TimeProvider = () => 0f;
    _previousSetZdoString = PowerSystemClusterManager.SetZdoString;
    PowerSystemClusterManager.SetZdoString = (zdo, key, val) =>
      _writtenStrings[(zdo.m_uid, key)] = val;

    if (ZdoManInstanceField != null)
    {
      _previousZdoMan = ZdoManInstanceField.GetValue(null);
      // Always install an isolated ZDOMan so leaked instances from other fixtures cannot hide test ZDOs.
      var zdoMan = RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      _zdoObjectsById = new Dictionary<ZDOID, ZDO>();
      ZdoManObjectsByIdField?.SetValue(zdoMan, _zdoObjectsById);
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    // Register test passive-consumer descriptors for Logistics crates now that VehicleLogistics is extracted.
    PowerSystemClusterManager.RegisterParticipant(new PowerClusterParticipantDescriptor(
      PowerPrefabNames.GetStableHashCode(LogisticsPrefabNames.SupplyCrate), LogisticsPrefabNames.SupplyCrate, PowerClusterRole.PassiveConsumer));
    PowerSystemClusterManager.RegisterParticipant(new PowerClusterParticipantDescriptor(
      PowerPrefabNames.GetStableHashCode(LogisticsPrefabNames.DemandCrate), LogisticsPrefabNames.DemandCrate, PowerClusterRole.PassiveConsumer));
    PowerSystemClusterManager.RegisterParticipant(new PowerClusterParticipantDescriptor(
      PowerPrefabNames.GetStableHashCode(LogisticsPrefabNames.BufferCrate), LogisticsPrefabNames.BufferCrate, PowerClusterRole.PassiveConsumer));
    PowerSystemClusterManager.RegisterParticipant(new PowerClusterParticipantDescriptor(
      PowerPrefabNames.GetStableHashCode(LogisticsPrefabNames.CollectorCrate), LogisticsPrefabNames.CollectorCrate, PowerClusterRole.PassiveConsumer));
    ResetState();
    PowerParticipantBootstrap.RegisterBuiltInParticipants();
    global::SwivelMechanisms.SwivelMechanismsPlugin.RegisterPowerParticipants();
  }

  [TearDown]
  public void TearDown()
  {
    ResetState();
    PowerParticipantBootstrap.RegisterBuiltInParticipants();
    global::SwivelMechanisms.SwivelMechanismsPlugin.RegisterPowerParticipants();
    ZdoManInstanceField?.SetValue(null, _previousZdoMan);
    _zdoObjectsById = null;
    if (_previousSetZdoString != null)
    {
      PowerSystemClusterManager.SetZdoString = _previousSetZdoString;
    }
    if (_previousLoggerTimeProvider != null)
    {
      LoggerProvider.TimeProvider = _previousLoggerTimeProvider;
    }
    LoggerProvider.FallbackLogSink = _previousLogSink;
  }

  private void ResetState()
  {
    ((IDictionary)RegistryByZdoIdField.GetValue(null)!).Clear();
    ((IDictionary)RegistryByDataField.GetValue(null)!).Clear();
    ((IList)RegistryStoragesField.GetValue(null)!).Clear();
    ((IList)RegistrySourcesField.GetValue(null)!).Clear();
    ((IList)RegistryConduitsField.GetValue(null)!).Clear();
    ((IList)RegistryConsumersField.GetValue(null)!).Clear();

    foreach (var zdo in _createdZdos)
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
      _zdoObjectsById?.Remove(zdo.m_uid);
    }
    _createdZdos.Clear();
    _writtenStrings.Clear();

    PowerSystemClusterManager.RebuildClusters();
    PowerSystemClusterManager.ResetPowerNetworkSimDataCache();
  }

  private static void RegisterDirectly(ZDO zdo, PowerSystemComputeData data)
  {
    var networkData = new PowerNetworkData(zdo, data);
    ((Dictionary<ZDOID, PowerNetworkData>)RegistryByZdoIdField.GetValue(null)!)[zdo.m_uid] = networkData;
    ((Dictionary<PowerSystemComputeData, PowerNetworkData>)RegistryByDataField.GetValue(null)!)[data] = networkData;
  }

  private ZDO CreateZdo(int prefabHash, Vector3 position, int vehicleId = 0)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, ++_nextZdoId);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    ZdoPositionField.SetValue(zdo, position);
    if (vehicleId != 0)
    {
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, vehicleId);
    }
    if (_zdoObjectsById != null)
    {
      _zdoObjectsById[zdo.m_uid] = zdo;
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  [Test]
  public void GetVehicleId_ReturnsParentIdOrZero()
  {
    Assert.That(PowerSystemClusterManager.GetVehicleId(null), Is.EqualTo(0));

    var worldZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero, vehicleId: 0);
    Assert.That(PowerSystemClusterManager.GetVehicleId(worldZdo), Is.EqualTo(0));

    var vehicleZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero, vehicleId: 777);
    Assert.That(PowerSystemClusterManager.GetVehicleId(vehicleZdo), Is.EqualTo(777));
  }

  [Test]
  public void RegisterPowerData_IgnoresNullUnknownLandVehicleAndDuplicates()
  {
    PowerSystemClusterManager.Init();

    PowerSystemClusterManager.RegisterPowerData(null!);

    var unknownZdo = CreateZdo(999999, Vector3.zero);
    PowerSystemClusterManager.RegisterPowerData(unknownZdo);
    Assert.That(PowerSystemRegistry.ContainsZDO(unknownZdo), Is.False);

    var landVehicleZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Consumer_LandVehicle, Vector3.zero);
    PowerSystemClusterManager.RegisterPowerData(landVehicleZdo);
    Assert.That(PowerSystemRegistry.ContainsZDO(landVehicleZdo), Is.False);

    var alreadyRegistered = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero);
    RegisterDirectly(alreadyRegistered, new PowerStorageData());
    PowerSystemClusterManager.RegisterPowerData(alreadyRegistered);
    Assert.That(PowerSystemRegistry.ContainsZDO(alreadyRegistered), Is.True);

    var removeMethod = typeof(PowerSystemClusterManager).GetMethod(
      "RemovePowerData",
      BindingFlags.Static | BindingFlags.NonPublic)!;
    removeMethod.Invoke(null, new object?[] { null });
    removeMethod.Invoke(null, new object?[] { unknownZdo });
  }

  [Test]
  public void RebuildClusters_VehiclePowerNodesFarApart_ShareSingleNetworkAndBuildSimData()
  {
    PowerSystemClusterManager.Init();

    const int vehicleId = 555;
    var generator = CreateZdo(PrefabNameHashes.Mechanism_Power_Source_Coal, new Vector3(0f, 0f, 0f), vehicleId);
    var storage = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, new Vector3(120f, 0f, 0f), vehicleId);
    var consumer = CreateZdo(PrefabNameHashes.Mechanism_Power_Consumer_Swivel, new Vector3(300f, 0f, 0f), vehicleId);
    var conduit = CreateZdo(PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate, new Vector3(-50f, 0f, 0f), vehicleId);

    RegisterDirectly(generator, new PowerSourceData());
    RegisterDirectly(storage, new PowerStorageData());
    RegisterDirectly(consumer, new PowerConsumerData());
    RegisterDirectly(conduit, new PowerConduitData());

    PowerSystemClusterManager.RebuildClusters();

    Assert.That(PowerSystemClusterManager.Networks, Has.Count.EqualTo(1));
    var networkEntry = PowerSystemClusterManager.Networks.Single();
    Assert.That(networkEntry.Value, Has.Count.EqualTo(4));

    var networkId = networkEntry.Key;
    foreach (var zdo in new[] { generator, storage, consumer, conduit })
    {
      Assert.That(_writtenStrings[(zdo.m_uid, VehicleZdoVars.PowerSystem_NetworkId)], Is.EqualTo(networkId));
    }

    // Missing network returns false
    Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData("missing-net", out _), Is.False);

    // Valid network builds sim data and caches it
    Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData), Is.True);
    Assert.That(simData.Sources, Has.Count.EqualTo(1));
    Assert.That(simData.Storages, Has.Count.EqualTo(1));
    Assert.That(simData.Consumers, Has.Count.EqualTo(1));
    Assert.That(simData.Conduits, Has.Count.EqualTo(1));

    // Cached lookup returns same instance; forceUpdate rebuilds
    Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var cachedSimData), Is.True);
    Assert.That(cachedSimData, Is.SameAs(simData));

    Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var rebuiltSimData, forceUpdate: true), Is.True);
    Assert.That(rebuiltSimData, Is.Not.SameAs(simData));
  }

  [Test]
  public void RebuildClusters_WorldNodesFarApart_RemainSeparateNetworks()
  {
    PowerSystemClusterManager.Init();

    var worldGen = CreateZdo(PrefabNameHashes.Mechanism_Power_Source_Eitr, new Vector3(0f, 0f, 0f), vehicleId: 0);
    var worldConsumer = CreateZdo(PrefabNameHashes.Mechanism_Power_Consumer_Swivel, new Vector3(25f, 0f, 0f), vehicleId: 0);

    RegisterDirectly(worldGen, new PowerSourceData());
    RegisterDirectly(worldConsumer, new PowerConsumerData());

    PowerSystemClusterManager.RebuildClusters();

    Assert.That(PowerSystemClusterManager.Networks, Has.Count.EqualTo(2));
  }

  [Test]
  public void RebuildClusters_UsesStableIdAndClientCannotPersistNetworkIds()
  {
    PowerSystemClusterManager.Init();

    const int vehicleId = 556;
    var source = CreateZdo(
      PrefabNameHashes.Mechanism_Power_Source_Coal,
      Vector3.zero,
      vehicleId);
    var storage = CreateZdo(
      PrefabNameHashes.Mechanism_Power_Storage_Eitr,
      new Vector3(1f, 0f, 0f),
      vehicleId);
    RegisterDirectly(source, new PowerSourceData());
    RegisterDirectly(storage, new PowerStorageData());

    PowerSystemClusterManager.RebuildClusters(canWriteNetworkIds: true);
    var firstId = PowerSystemClusterManager.Networks.Single().Key;
    Assert.That(firstId, Is.EqualTo($"power_{source.m_uid.UserID}_{source.m_uid.ID}"));
    Assert.That(_writtenStrings, Has.Count.EqualTo(2));

    _writtenStrings.Clear();
    PowerSystemClusterManager.RebuildClusters(canWriteNetworkIds: false);

    Assert.That(PowerSystemClusterManager.Networks.Single().Key, Is.EqualTo(firstId));
    Assert.That(_writtenStrings, Is.Empty);
  }

  [Test]
  public void IsLogisticsPowerNode_IdentifiesCratesAndExcludesMutablePowerNodes()
  {
    PowerSystemClusterManager.Init();
    var nameToHash = (Dictionary<string, int>)typeof(PowerSystemClusterManager)
      .GetField("_powerNameToHash", BindingFlags.Static | BindingFlags.NonPublic)!
      .GetValue(null)!;

    Assert.Multiple(() =>
    {
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
        nameToHash[LogisticsPrefabNames.SupplyCrate]), Is.True);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
        nameToHash[LogisticsPrefabNames.DemandCrate]), Is.True);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
        nameToHash[LogisticsPrefabNames.BufferCrate]), Is.True);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
        nameToHash[LogisticsPrefabNames.CollectorCrate]), Is.True);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
        PrefabNameHashes.Mechanism_Power_Storage_Eitr), Is.False);
    });
  }

  [Test]
  public void CreatePowerDataForZdo_LogisticsCrates_CreateNonDemandingConsumers()
  {
    PowerSystemClusterManager.Init();

    var nameToHash = (Dictionary<string, int>)typeof(PowerSystemClusterManager)
      .GetField("_powerNameToHash", BindingFlags.Static | BindingFlags.NonPublic)!
      .GetValue(null)!;
    var createMethod = typeof(PowerSystemClusterManager)
      .GetMethod("CreatePowerDataForZdo", BindingFlags.Static | BindingFlags.NonPublic)!;

    var supply = CreateZdo(nameToHash[LogisticsPrefabNames.SupplyCrate], new Vector3(0f, 0f, 0f), vehicleId: 0);
    var demand = CreateZdo(nameToHash[LogisticsPrefabNames.DemandCrate], new Vector3(2f, 0f, 0f), vehicleId: 0);
    var buffer = CreateZdo(nameToHash[LogisticsPrefabNames.BufferCrate], new Vector3(4f, 0f, 0f), vehicleId: 0);
    var collector = CreateZdo(nameToHash[LogisticsPrefabNames.CollectorCrate], new Vector3(6f, 0f, 0f), vehicleId: 0);

    var supplyData = createMethod.Invoke(null, new object[] { supply }) as PowerConsumerData;
    var demandData = createMethod.Invoke(null, new object[] { demand }) as PowerConsumerData;
    var bufferData = createMethod.Invoke(null, new object[] { buffer }) as PowerConsumerData;
    var collectorData = createMethod.Invoke(null, new object[] { collector }) as PowerConsumerData;

    Assert.That(supplyData, Is.Not.Null);
    Assert.That(demandData, Is.Not.Null);
    Assert.That(bufferData, Is.Not.Null);
    Assert.That(collectorData, Is.Not.Null);
    Assert.That(supplyData!.IsDemanding, Is.False);
    Assert.That(demandData!.IsDemanding, Is.False);
    Assert.That(bufferData!.IsDemanding, Is.False);
    Assert.That(collectorData!.IsDemanding, Is.False);
  }

  [Test]
  public void RebuildClusters_PylonBridgesStorageAndLogisticsCrateBeyond8Meters_AndSyncsNetworkId()
  {
    PowerSystemClusterManager.Init();
    var prevPylonRange = PowerSystemComputeData.PowerRangePylonDefault;
    var prevMechRange = PowerSystemComputeData.PowerRangeDefault;
    try
    {
      PowerSystemComputeData.PowerRangePylonDefault = 20f;
      PowerSystemComputeData.PowerRangeDefault = 10f;

      var nameToHash = (Dictionary<string, int>)typeof(PowerSystemClusterManager)
        .GetField("_powerNameToHash", BindingFlags.Static | BindingFlags.NonPublic)!
        .GetValue(null)!;

      var storage = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, new Vector3(0f, 0f, 0f), vehicleId: 0);
      var pylon = CreateZdo(PrefabNameHashes.Mechanism_Power_Pylon, new Vector3(14f, 0f, 0f), vehicleId: 0);
      var crate = CreateZdo(nameToHash[LogisticsPrefabNames.SupplyCrate], new Vector3(16f, 0f, 0f), vehicleId: 0);

      var storageData = new PowerStorageData();
      var pylonData = new PowerPylonData();
      var crateData = new PowerConsumerData { IsDemanding = false };

      RegisterDirectly(storage, storageData);
      RegisterDirectly(pylon, pylonData);
      RegisterDirectly(crate, crateData);

      PowerSystemClusterManager.RebuildClusters();

      Assert.That(PowerSystemClusterManager.Networks, Has.Count.EqualTo(1));
      var networkId = PowerSystemClusterManager.Networks.Single().Key;
      Assert.That(crateData.NetworkId, Is.EqualTo(networkId));
      Assert.That(storageData.NetworkId, Is.EqualTo(networkId));
      Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData(networkId, out var simData), Is.True);
      Assert.That(simData.Storages, Has.Count.EqualTo(1));
      Assert.That(simData.Consumers, Is.Empty);
    }
    finally
    {
      PowerSystemComputeData.PowerRangePylonDefault = prevPylonRange;
      PowerSystemComputeData.PowerRangeDefault = prevMechRange;
    }
  }

  [Test]
  public void CreatePowerDataForZdo_AndIsLogisticsPowerNode_CoverCoreAndParticipantBranches()
  {
    PowerSystemClusterManager.Init();

    var nameToHash = (Dictionary<string, int>)typeof(PowerSystemClusterManager)
      .GetField("_powerNameToHash", BindingFlags.Static | BindingFlags.NonPublic)!
      .GetValue(null)!;
    var powerHashes = (HashSet<int>)typeof(PowerSystemClusterManager)
      .GetField("_powerHashes", BindingFlags.Static | BindingFlags.NonPublic)!
      .GetValue(null)!;

    const int unknownHash = -192837465;
    powerHashes.Add(unknownHash);

    var prevPylonRange = PowerSystemConfig.PowerPylonRange;
    var prevMechRange = PowerSystemConfig.PowerMechanismRange;
    var tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_pwr_cluster_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(tempCfgPath, false) { SaveOnConfigSet = false };

    try
    {
      PowerSystemConfig.PowerPylonRange = cfg.Bind("PowerSystem", "PowerPylonRange", 30f);
      PowerSystemConfig.PowerMechanismRange = cfg.Bind("PowerSystem", "PowerMechanismRange", 12f);

      var chargeZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Conduit_Charge_Plate], Vector3.zero);
      var drainZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate], Vector3.zero);
      var storageZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Storage_Eitr], Vector3.zero);
      var sourceEitrZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Source_Eitr], Vector3.zero);
      var sourceCoalZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Source_Coal], Vector3.zero);
      var pylonZdo = CreateZdo(nameToHash[PowerPrefabNames.Mechanism_Power_Pylon], Vector3.zero);
      var unknownZdo = CreateZdo(unknownHash, Vector3.zero);

      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(null), Is.Null);
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(chargeZdo), Is.InstanceOf<PowerConduitData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(drainZdo), Is.InstanceOf<PowerConduitData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(storageZdo), Is.InstanceOf<PowerStorageData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(sourceEitrZdo), Is.InstanceOf<PowerSourceData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(sourceCoalZdo), Is.InstanceOf<PowerSourceData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(pylonZdo), Is.InstanceOf<PowerPylonData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForZdo(unknownZdo), Is.Null);

      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.Source), Is.InstanceOf<PowerSourceData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.Storage), Is.InstanceOf<PowerStorageData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.Consumer), Is.InstanceOf<PowerConsumerData>());
      var passive = PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.PassiveConsumer) as PowerConsumerData;
      Assert.That(passive, Is.Not.Null);
      Assert.That(passive!.IsDemanding, Is.False);
      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.Conduit), Is.InstanceOf<PowerConduitData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.Pylon), Is.InstanceOf<PowerPylonData>());
      Assert.That(PowerSystemClusterManager.CreatePowerDataForRole(storageZdo, PowerClusterRole.None), Is.Null);

      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(nameToHash[LogisticsPrefabNames.SupplyCrate]), Is.True);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(nameToHash[PowerPrefabNames.Mechanism_Power_Storage_Eitr]), Is.False);
      Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(unknownHash), Is.False);

      var created = PowerSystemClusterManager.CreatePowerDataForZdo(storageZdo);
      Assert.That(created, Is.Not.Null);
      PowerSystemClusterManager.RegisterPowerData(storageZdo);
      Assert.That(PowerSystemRegistry.ContainsZDO(storageZdo), Is.True);
    }
    finally
    {
      powerHashes.Remove(unknownHash);
      PowerSystemConfig.PowerPylonRange = prevPylonRange;
      PowerSystemConfig.PowerMechanismRange = prevMechRange;
      if (File.Exists(tempCfgPath)) File.Delete(tempCfgPath);
    }
  }
}
