using PowerSystem.Config;
using PowerSystem.UI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using NSubstitute;
using NUnit.Framework;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Integrations;
using PowerSystem.Services;
using ValheimVehicles.Integrations.PowerSystem;
using ValheimVehicles.Integrations.RailSystem;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.SharedScripts.Logistics;
using PowerSystem.SharedScripts;
using ValheimVehicles.SharedScripts.RailSystem;
using PowerSystem.Compute;
using PowerSystem.Enums;
using ValheimVehicles.Structs;
using ValheimVehicles.UI;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
public class PowerNetworkServiceTests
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
  private static readonly FieldInfo RegistryPylonsField =
    typeof(PowerSystemRegistry).GetField("_pylons", BindingFlags.Static | BindingFlags.NonPublic)!;

  private readonly List<ZDO> _createdZdos = new();
  private Dictionary<ZDOID, ZDO>? _zdoObjectsById;
  private static uint _nextZdoId = 50000;
  private Action<LogLevel, string>? _previousLogSink;
  private Func<float>? _previousLoggerTimeProvider;
  private Action<ZDO, string, string>? _previousSetZdoString;
  private Action<ZDO, string, float>? _previousSetZdoFloat;
  private object? _previousZdoMan;
  private string _tempConfigPath = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _previousLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _previousLoggerTimeProvider = LoggerProvider.TimeProvider;
    LoggerProvider.TimeProvider = () => 0f;
    _previousSetZdoString = PowerSystemClusterManager.SetZdoString;
    PowerSystemClusterManager.SetZdoString = (_, _, _) => { };
    _previousSetZdoFloat = PowerNetworkService.SetZdoFloat;
    PowerNetworkService.SetZdoFloat = (_, _, _) => { };

    if (PowerSystemConfig.PowerPylonRange == null || PowerSystemConfig.PowerMechanismRange == null)
    {
      _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vv_pwr_svc_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(_tempConfigPath, false);
      PowerSystemConfig.PowerPylonRange ??= cfg.Bind("PowerSystem", "PowerPylonRange", 30f);
      PowerSystemConfig.PowerMechanismRange ??= cfg.Bind("PowerSystem", "PowerMechanismRange", 12f);
    }

    if (ZdoManInstanceField != null)
    {
      _previousZdoMan = ZdoManInstanceField.GetValue(null);
      var zdoMan = RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan));
      _zdoObjectsById = new Dictionary<ZDOID, ZDO>();
      ZdoManObjectsByIdField?.SetValue(zdoMan, _zdoObjectsById);
      ZdoManInstanceField.SetValue(null, zdoMan);
    }

    PowerServiceRegistry.Reset();
    ResetState();
  }

  [TearDown]
  public void TearDown()
  {
    ResetState();
    PowerServiceRegistry.Reset();
    ZdoManInstanceField?.SetValue(null, _previousZdoMan);
    _zdoObjectsById = null;
    if (_previousSetZdoString != null)
    {
      PowerSystemClusterManager.SetZdoString = _previousSetZdoString;
    }
    if (_previousSetZdoFloat != null)
    {
      PowerNetworkService.SetZdoFloat = _previousSetZdoFloat;
    }
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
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
    ((IList)RegistryPylonsField.GetValue(null)!).Clear();
    PowerSystemClusterManager._participants.Clear();

    foreach (var zdo in _createdZdos)
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
      _zdoObjectsById?.Remove(zdo.m_uid);
    }
    _createdZdos.Clear();

    PowerSystemClusterManager.RebuildClusters();
    PowerSystemClusterManager.ResetPowerNetworkSimDataCache();
  }

  private ZDO CreateZdo(int prefabHash, Vector3 pos, int vehicleId = 0)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(1L, ++_nextZdoId);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    ZdoPositionField.SetValue(zdo, pos);
    if (_zdoObjectsById != null)
    {
      _zdoObjectsById[zdo.m_uid] = zdo;
    }
    if (vehicleId != 0)
    {
      ZDOExtraData.Set(zdo.m_uid, VehicleZdoVars.MBParentId, vehicleId);
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  private static void RegisterDirectly(ZDO zdo, PowerSystemComputeData data)
  {
    var networkData = new PowerNetworkData(zdo, data);
    ((Dictionary<ZDOID, PowerNetworkData>)RegistryByZdoIdField.GetValue(null)!)[zdo.m_uid] = networkData;
    ((Dictionary<PowerSystemComputeData, PowerNetworkData>)RegistryByDataField.GetValue(null)!)[data] = networkData;
    if (data is PowerStorageData storage) ((List<PowerStorageData>)RegistryStoragesField.GetValue(null)!).Add(storage);
    else if (data is PowerSourceData source) ((List<PowerSourceData>)RegistrySourcesField.GetValue(null)!).Add(source);
    else if (data is PowerConduitData conduit) ((List<PowerConduitData>)RegistryConduitsField.GetValue(null)!).Add(conduit);
    else if (data is PowerConsumerData consumer) ((List<PowerConsumerData>)RegistryConsumersField.GetValue(null)!).Add(consumer);
    else if (data is PowerPylonData pylon) ((List<PowerPylonData>)RegistryPylonsField.GetValue(null)!).Add(pylon);
  }

  [Test]
  public void NetworkEnergy_QueryConsumeAndReserveRefund_WorkAcrossStorages()
  {
    var service = PowerNetworkService.Instance;
    Assert.That(service.IsPowerSystemActive, Is.True);

    var zdo1 = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, new Vector3(0, 0, 0));
    var zdo2 = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, new Vector3(2, 0, 0));
    var s1 = new PowerStorageData(zdo1) { Energy = 30f, EnergyCapacity = 100f };
    var s2 = new PowerStorageData(zdo2) { Energy = 50f, EnergyCapacity = 100f };
    RegisterDirectly(zdo1, s1);
    RegisterDirectly(zdo2, s2);
    PowerSystemClusterManager.RebuildClusters();

    Assert.That(service.TryFindNearestNetwork(new Vector3(1, 0, 0), 10f, out var netId), Is.True);
    Assert.That(service.TryFindNearestNetwork(new Vector3(500, 0, 0), 10f, out _), Is.False);
    Assert.That(service.TryFindNearestNetwork(Vector3.zero, -1f, out _), Is.False);
    Assert.That(service.TryFindNearestNetwork(Vector3.zero, float.NaN, out _), Is.False);

    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(80f).Within(0.01f));
    Assert.That(service.GetAvailableNetworkEnergy(""), Is.EqualTo(0f));
    Assert.That(service.GetAvailableNetworkEnergy("missing"), Is.EqualTo(0f));

    // Partial consume
    Assert.That(service.ConsumeNetworkEnergy(netId, 40f), Is.EqualTo(40f).Within(0.01f));
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(40f).Within(0.01f));
    Assert.That(service.ConsumeNetworkEnergy("", 5f), Is.EqualTo(0f));
    Assert.That(service.ConsumeNetworkEnergy(netId, float.NaN), Is.EqualTo(0f));
    Assert.That(service.ConsumeNetworkEnergy("missing", 5f), Is.EqualTo(0f));

    // All-or-nothing consume
    Assert.That(service.TryConsumeNetworkEnergy(netId, 100f), Is.False);
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(40f).Within(0.01f));
    Assert.That(service.TryConsumeNetworkEnergy(netId, 15f), Is.True);
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(25f).Within(0.01f));
    Assert.That(service.TryConsumeNetworkEnergy(netId, 0f), Is.True);
    Assert.That(service.TryConsumeNetworkEnergy(netId, float.NaN), Is.False);
    Assert.That(service.TryConsumeNetworkEnergy("", 5f), Is.False);
    Assert.That(service.TryConsumeNetworkEnergy("missing", 5f), Is.False);

    // Reserve + Refund
    Assert.That(service.TryReserveNetworkEnergy(netId, 50f, out var failRes), Is.False);
    Assert.That(failRes, Is.Null);
    Assert.That(service.TryReserveNetworkEnergy(netId, 20f, out var res), Is.True);
    Assert.That(res, Is.Not.Null);
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(5f).Within(0.01f));

    service.RefundReservation(res);
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(25f).Within(0.01f));
    // Double refund is idempotent
    service.RefundReservation(res);
    Assert.That(service.GetAvailableNetworkEnergy(netId), Is.EqualTo(25f).Within(0.01f));
    service.RefundReservation(null);

    // Zero/invalid reservations
    Assert.That(service.TryReserveNetworkEnergy(netId, 0f, out var zeroRes), Is.True);
    Assert.That(zeroRes, Is.Not.Null);
    Assert.That(service.TryReserveNetworkEnergy(netId, float.NaN, out _), Is.False);
    Assert.That(service.TryReserveNetworkEnergy("", 5f, out _), Is.False);
    Assert.That(service.TryReserveNetworkEnergy("missing", 5f, out _), Is.False);

    // Summary, config props, status helpers
    Assert.That(service.PylonConnectionRange, Is.EqualTo(PowerSystemConfig.PowerPylonRange.Value));
    Assert.That(service.DoSwivelsRequirePower, Is.True);
    service.GetNetworkEnergySummary("", out var emptyAvail, out var emptyCap);
    Assert.That(emptyAvail, Is.EqualTo(0f));
    Assert.That(emptyCap, Is.EqualTo(0f));
    service.GetNetworkEnergySummary("missing", out var missAvail, out var missCap);
    Assert.That(missAvail, Is.EqualTo(0f));
    Assert.That(missCap, Is.EqualTo(0f));
    service.GetNetworkEnergySummary(netId, out var netAvail, out var netCap);
    Assert.That(netAvail, Is.EqualTo(25f).Within(0.01f));
    Assert.That(netCap, Is.EqualTo(200f).Within(0.01f));
    Assert.That(service.GetMechanismRequiredPowerStatus(true), Is.Not.Null);
    Assert.That(service.GetNetworkPowerStatusString(netId), Is.Not.Null);

    // PowerConsumerDataHandle + RegisterZdoHooks / UnregisterZdoHooks
    Assert.Throws<ArgumentNullException>(() => new PowerNetworkService.PowerConsumerDataHandle(null!));
    var consumerZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero);
    var consumerData = new PowerConsumerData(consumerZdo) { NetworkId = netId };
    RegisterDirectly(consumerZdo, consumerData);
    var handle = new PowerNetworkService.PowerConsumerDataHandle(consumerData);
    Assert.That(handle.Data, Is.SameAs(consumerData));
    Assert.That(handle.NetworkId, Is.EqualTo(netId));
    handle.SetDemandState(true);
    Assert.That(handle.IsDemanding, Is.True);
    handle.SetPowerIntensity((int)PowerIntensityLevel.High);
    handle.Save();
    handle.Load();
    _ = handle.IsPowerDenied;

    PowerNetworkService.RegisterZdoHooks();
    try
    {
      Assert.That(PowerConsumerHookRegistry.CreateConsumerHandle("not-a-zdo"), Is.Null);
      var createdHandle = PowerConsumerHookRegistry.CreateConsumerHandle(consumerZdo);
      Assert.That(createdHandle, Is.InstanceOf<PowerNetworkService.PowerConsumerDataHandle>());
      PowerConsumerHookRegistry.SetConsumerDemand("not-a-zdo", true);
      PowerConsumerHookRegistry.SetConsumerDemand(consumerZdo, false, notifyNearby: false);
      PowerConsumerHookRegistry.SetConsumerDemand(consumerZdo, true, notifyNearby: true);
    }
    finally
    {
      PowerNetworkService.UnregisterZdoHooks();
    }
  }

  [Test]
  public void VehicleOnboardStorageAndSources_QueryConsumeAndCharge()
  {
    var service = PowerNetworkService.Instance;
    const int vehicleId = 9001;

    var storageZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero, vehicleId);
    var otherVehicleStorageZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Storage_Eitr, Vector3.zero, 9002);
    var storage = new PowerStorageData(storageZdo) { Energy = 40f, EnergyCapacity = 100f };
    var otherStorage = new PowerStorageData(otherVehicleStorageZdo) { Energy = 75f, EnergyCapacity = 100f };
    RegisterDirectly(storageZdo, storage);
    RegisterDirectly(otherVehicleStorageZdo, otherStorage);

    service.GetVehicleOnboardStorageTotals(0, out var zeroE, out var zeroC);
    Assert.That(zeroE, Is.EqualTo(0f));
    Assert.That(zeroC, Is.EqualTo(0f));

    service.GetVehicleOnboardStorageTotals(vehicleId, out var totalE, out var totalC);
    Assert.That(totalE, Is.EqualTo(40f).Within(0.01f));
    Assert.That(totalC, Is.EqualTo(100f).Within(0.01f));

    Assert.That(service.ConsumeVehicleOnboardStorageEnergy(0, 10f), Is.EqualTo(0f));
    Assert.That(service.ConsumeVehicleOnboardStorageEnergy(vehicleId, -1f), Is.EqualTo(0f));
    Assert.That(service.ConsumeVehicleOnboardStorageEnergy(vehicleId, 15f), Is.EqualTo(15f).Within(0.01f));
    Assert.That(storage.Energy, Is.EqualTo(25f).Within(0.01f));
    Assert.That(otherStorage.Energy, Is.EqualTo(75f).Within(0.01f));

    // Onboard source + drain conduit
    var sourceZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Source_Eitr, Vector3.zero, vehicleId);
    var source = new PowerSourceData(sourceZdo)
    {
      Fuel = 10f,
      FuelCapacity = 10f,
      FuelEnergyYield = 100f,
      OutputRate = 10f
    };
    var drainConduitZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Conduit_Drain_Plate, Vector3.zero, vehicleId);
    var drainConduit = new PowerConduitData(drainConduitZdo) { Mode = PowerConduitMode.Drain };
    var chargeConduitZdo = CreateZdo(PrefabNameHashes.Mechanism_Power_Conduit_Charge_Plate, Vector3.zero, vehicleId);
    var chargeConduit = new PowerConduitData(chargeConduitZdo) { Mode = PowerConduitMode.Charge };
    RegisterDirectly(sourceZdo, source);
    RegisterDirectly(drainConduitZdo, drainConduit);
    RegisterDirectly(chargeConduitZdo, chargeConduit);

    Assert.That(service.ChargeVehicleFromOnboardSources(0, 1f, 10f, 10f), Is.EqualTo(0f));
    Assert.That(service.ChargeVehicleFromOnboardSources(vehicleId, 0f, 10f, 10f), Is.EqualTo(0f));
    Assert.That(service.ChargeVehicleFromOnboardSources(vehicleId, 1f, 0f, 10f), Is.EqualTo(0f));
    Assert.That(service.ChargeVehicleFromOnboardSources(vehicleId, 1f, 10f, 0f), Is.EqualTo(0f));

    var transferred = service.ChargeVehicleFromOnboardSources(vehicleId, 1f, 15f, 10f);
    Assert.That(transferred, Is.GreaterThan(0f));
  }

  [Test]
  public void ClusterParticipants_CreateDataJoinRangeAndBuildSimData_ForAllRoles()
  {
    var service = PowerNetworkService.Instance;
    Assert.Throws<ArgumentNullException>(() => service.RegisterClusterParticipant(null!));

    var roles = new[]
    {
      (Hash: 81001, Name: "Mod_Source", Role: PowerClusterRole.Source, Range: 0f),
      (Hash: 81002, Name: "Mod_Storage", Role: PowerClusterRole.Storage, Range: 48f),
      (Hash: 81003, Name: "Mod_Consumer", Role: PowerClusterRole.Consumer, Range: 0f),
      (Hash: 81004, Name: "Mod_Passive", Role: PowerClusterRole.PassiveConsumer, Range: 0f),
      (Hash: 81005, Name: "Mod_Conduit", Role: PowerClusterRole.Conduit, Range: 0f),
      (Hash: 81006, Name: "Mod_Pylon", Role: PowerClusterRole.Pylon, Range: 72f),
      (Hash: 81007, Name: "Mod_None", Role: PowerClusterRole.None, Range: 0f)
    };

    var zdos = new List<ZDO>();
    foreach (var r in roles)
    {
      var desc = new PowerClusterParticipantDescriptor(r.Hash, r.Name, r.Role, r.Range);
      service.RegisterClusterParticipant(desc);
      Assert.That(service.TryGetClusterParticipant(r.Hash, out var found), Is.True);
      Assert.That(found, Is.SameAs(desc));

      var zdo = CreateZdo(r.Hash, Vector3.zero);
      var data = PowerSystemClusterManager.CreatePowerDataForZdo(zdo);
      if (r.Role == PowerClusterRole.None)
      {
        Assert.That(data, Is.Null);
      }
      else
      {
        Assert.That(data, Is.Not.Null);
        if (r.Role == PowerClusterRole.PassiveConsumer)
        {
          Assert.That(((PowerConsumerData)data!).IsDemanding, Is.False);
        }
        RegisterDirectly(zdo, data!);
      }

      if (r.Range > 0f)
      {
        Assert.That(PowerSystemClusterManager.GetNodeJoinRange(zdo), Is.GreaterThanOrEqualTo(r.Range));
      }

      zdos.Add(zdo);
    }

    Assert.That(service.GetClusterParticipants(), Has.Count.EqualTo(roles.Length));

    PowerSystemClusterManager.BuildPowerNetworkSimData("custom_net", zdos);
    Assert.That(PowerSystemClusterManager._cachedSimulateData.TryGetValue("custom_net", out var simData), Is.True);
    Assert.That(simData!.Sources, Has.Count.EqualTo(1));
    Assert.That(simData.Storages, Has.Count.EqualTo(1));
    Assert.That(simData.Consumers, Has.Count.EqualTo(1));
    Assert.That(simData.Conduits, Has.Count.EqualTo(1));
    Assert.That(simData.Pylons, Has.Count.EqualTo(1));

    Assert.That(service.UnregisterClusterParticipant(81001), Is.True);
    Assert.That(service.UnregisterClusterParticipant(81001), Is.False);
  }

  [Test]
  public void Phase1DecouplingHooks_PowerVisualsPoolUiAndConfigEvents_WorkWithoutHostCoupling()
  {
    // PowerNetworkController.Visual 2-arg overload works without reading SwivelComponent
    var freeStatus = PowerNetworkController.GetMechanismRequiredPowerStatus(false, requiresPower: false);
    Assert.That(freeStatus, Does.Contain("∞"));
    var poweredStatus = PowerNetworkController.GetMechanismRequiredPowerStatus(true, requiresPower: true);
    var unpoweredStatus = PowerNetworkController.GetMechanismRequiredPowerStatus(false, requiresPower: true);
    Assert.That(poweredStatus, Is.Not.EqualTo(unpoweredStatus));

    // PowerTransferVisualPool.BeamMaterialProvider seam
    var prevBeamProvider = PowerTransferVisualPool.BeamMaterialProvider;
    try
    {
      PowerTransferVisualPool.BeamMaterialProvider = null;
      Assert.That(PowerTransferVisualPool.ResolveSharedBeamMaterial(), Is.Null);

      var fakeMat = (Material)RuntimeHelpers.GetUninitializedObject(typeof(Material));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)?
        .SetValue(fakeMat, new IntPtr(1));
      PowerTransferVisualPool.BeamMaterialProvider = () => fakeMat;
      Assert.That(PowerTransferVisualPool.ResolveSharedBeamMaterial(), Is.SameAs(fakeMat));
    }
    finally
    {
      PowerTransferVisualPool.BeamMaterialProvider = prevBeamProvider;
    }

    // PowerSettingsUIPanel.ShouldBlockGameInputProvider seam
    var prevInputProvider = PowerSettingsUIPanel.ShouldBlockGameInputProvider;
    try
    {
      PowerSettingsUIPanel.ShouldBlockGameInputProvider = null;
      _ = PowerSettingsUIPanel.ResolveShouldBlockGameInput();
      PowerSettingsUIPanel.ShouldBlockGameInputProvider = () => true;
      Assert.That(PowerSettingsUIPanel.ResolveShouldBlockGameInput(), Is.True);
      PowerSettingsUIPanel.ShouldBlockGameInputProvider = () => false;
      Assert.That(PowerSettingsUIPanel.ResolveShouldBlockGameInput(), Is.False);
    }
    finally
    {
      PowerSettingsUIPanel.ShouldBlockGameInputProvider = prevInputProvider;
    }

    // PowerSystemConfig decoupling events
    if (PowerSystemConfig.SwivelPowerDrain == null || PowerSystemConfig.LandVehicle_PowerDrain == null)
    {
      var cfgPath = Path.Combine(Path.GetTempPath(), $"vv_pwr_cfg_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(cfgPath, false) { SaveOnConfigSet = false };
      PowerSystemConfig.SwivelPowerDrain ??= cfg.Bind("PowerSystem", "SwivelPowerDrain", 1f);
      PowerSystemConfig.LandVehicle_PowerDrain ??= cfg.Bind("PowerSystem", "LandVehicle_PowerDrain", 1f);
    }

    var consumerEventCount = 0;
    var vehicleEventCount = 0;
    Action onConsumer = () => consumerEventCount++;
    Action onVehicle = () => vehicleEventCount++;
    PowerSystemConfig.OnPowerConsumerConfigUpdated += onConsumer;
    PowerSystemConfig.OnVehiclePowerConfigUpdated += onVehicle;
    try
    {
      PowerSystemConfig.UpdatePowerConsumers();
      PowerSystemConfig.UpdateVehiclePower();
      Assert.That(consumerEventCount, Is.EqualTo(1));
      Assert.That(vehicleEventCount, Is.EqualTo(1));
    }
    finally
    {
      PowerSystemConfig.OnPowerConsumerConfigUpdated -= onConsumer;
      PowerSystemConfig.OnVehiclePowerConfigUpdated -= onVehicle;
    }
  }

  [Test]
  public void Step2Decoupling_ParticipantBootstrap_Logistics_Fabrication_And_SwivelStatus()
  {
    PowerServiceRegistry.Reset();
    PowerSystemClusterManager._participants.Clear();
    PowerSystemClusterManager._powerHashes.Clear();

    // 1. Pre-register built-in participants before PowerSystem registers -> replay verifies load-order independence
    var registeredCount = PowerParticipantBootstrap.RegisterBuiltInParticipants();
    Assert.That(registeredCount, Is.EqualTo(2));
    Assert.That(PowerServiceRegistry.IsPowerSystemActive, Is.False);

    // Register PowerNetworkService later -> should replay all 4 participants automatically
    PowerServiceRegistry.Register(PowerNetworkService.Instance);
    Assert.That(PowerSystemClusterManager.IsLogisticsPowerNode(
      PrefabNameHashes.Mechanism_Power_Storage_Eitr), Is.False);

    // 2. PowerNetworkController.GetMechanismRequiredPowerStatus respects PowerServiceRegistry.IsPowerSystemActive
    var prevPowered = SwivelComponent.IsPoweredSwivel;
    try
    {
      SwivelComponent.IsPoweredSwivel = true;
      PowerServiceRegistry.Reset();
      Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(false), Does.Contain("∞"));
      PowerServiceRegistry.Register(PowerNetworkService.Instance);
      Assert.That(PowerNetworkController.GetMechanismRequiredPowerStatus(false), Does.Not.Contain("∞"));
    }
    finally
    {
      SwivelComponent.IsPoweredSwivel = prevPowered;
    }

    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);
    mockService.TryConsumeNetworkEnergy("net_a", 5f).Returns(true);
    mockService.TryConsumeNetworkEnergy("net_a", 99f).Returns(false);
    mockService.GetAvailableNetworkEnergy("net_a").Returns(42f);

    // 5. VehicleFabricationController.GetStationAvailableEitr / Zdo
    PowerServiceRegistry.Reset();
    Assert.That(VehicleFabricationController.GetStationAvailableEitr(null!), Is.EqualTo(0f));
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("station_1"),
      Is.EqualTo(0f));
    PowerServiceRegistry.Register(mockService);
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo(""), Is.EqualTo(0f));
    Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("missing_station"), Is.EqualTo(0f));

    // Active RailNetworkController with a station and connected power network
    var prevRailInstance = RailNetworkController.Instance;
    var railController = (RailNetworkController)
      RuntimeHelpers.GetUninitializedObject(typeof(RailNetworkController));
    typeof(UnityEngine.Object)
      .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)?
      .SetValue(railController, new IntPtr(1));
    typeof(RailNetworkController)
      .GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
      ?.SetValue(null, railController);
    try
    {
      var simProp = typeof(RailNetworkController)
        .GetField("<Simulation>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var sim = new RailNetworkSimulationCore();
      Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData
      {
        StationId = "st_eitr_empty",
        Name = "Empty Station",
        Position = Vector3.zero,
        PowerNetworkId = string.Empty
      }, out _), Is.True);
      Assert.That(sim.Graph.AddOrUpdateStation(new VehicleStationData
      {
        StationId = "st_eitr_1",
        Name = "Powered Station",
        Position = Vector3.zero,
        PowerNetworkId = "net_a"
      }, out _), Is.True);
      simProp.SetValue(railController, sim);
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Register(VehicleRails.Services.RailNetworkService.Instance);

      // No connected power networks -> 0
      Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("st_eitr_empty"), Is.EqualTo(0f));
      // Unknown station -> 0
      Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("unknown_station"), Is.EqualTo(0f));
      // Connected power network -> sums mockService.GetAvailableNetworkEnergy("net_a") == 42f
      Assert.That(VehicleFabricationController.GetStationAvailableEitrZdo("st_eitr_1"), Is.EqualTo(42f));

      // Exercise GetStationAvailableEitr(station) forwarding path
      var fakeStation = (VehicleStationComponent)
        RuntimeHelpers.GetUninitializedObject(typeof(VehicleStationComponent));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)?
        .SetValue(fakeStation, new IntPtr(1));
      typeof(VehicleStationComponent)
        .GetField("_stationId", BindingFlags.Instance | BindingFlags.NonPublic)!
        .SetValue(fakeStation, "st_eitr_1");
      Assert.That(VehicleFabricationController.GetStationAvailableEitr(fakeStation), Is.EqualTo(42f));
    }
    finally
    {
      Zolantris.ModUtils.Interfaces.RailServiceRegistry.Reset();
      typeof(RailNetworkController)
        .GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)
        ?.SetValue(null, prevRailInstance);
    }
  }

  [Test]
  public void ConsumeNetworkEnergy_And_ResolveSource_FallBackToDrainPlateWhenNoStorageOrPylon()
  {
    var service = PowerNetworkService.Instance;
    var conduitZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate.GetStableHashCode(), new Vector3(3f, 0f, 0f));
    var conduit = new PowerConduitData(conduitZdo)
    {
      Mode = PowerConduitMode.Drain
    };
    var usedEitr = 0f;
    var player = new PowerConduitData.PlayerEitrData(9001L, 50f, 100f, conduit)
    {
      Request_UseEitr = (_, amt) => usedEitr += amt
    };
    conduit.PlayerPeerToData.Add(player.PlayerId, player);

    const string netId = "net_drain_only";
    var simData = new PowerSimulationData();
    simData.Conduits.Add(conduit);
    PowerSystemClusterManager._networks[netId] = new List<ZDO> { conduitZdo };
    PowerSystemClusterManager._cachedSimulateData[netId] = simData;

    try
    {
      var consumed = service.ConsumeNetworkEnergy(netId, 1f);
      Assert.That(consumed, Is.EqualTo(1f).Within(0.0001f));
      Assert.That(usedEitr, Is.EqualTo(10f).Within(0.0001f));

      var resolved = PowerNetworkService.TryResolveNodeTransferSourcePosition(
        netId,
        0,
        new Vector3(5f, 0f, 0f),
        16f,
        out var sourcePos);
      Assert.That(resolved, Is.True);
      Assert.That(sourcePos, Is.EqualTo(new Vector3(3f, 0f, 0f)));

      var outOfRange = PowerNetworkService.TryResolveNodeTransferSourcePosition(
        netId,
        0,
        new Vector3(100f, 0f, 0f),
        10f,
        out _);
      Assert.That(outOfRange, Is.False);
    }
    finally
    {
      PowerSystemClusterManager._networks.Remove(netId);
      PowerSystemClusterManager._cachedSimulateData.Remove(netId);
    }
  }
}
