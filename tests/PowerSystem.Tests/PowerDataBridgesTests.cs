using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;
using PowerSystem.Config;
using PowerSystem.Services;
using PowerSystem.Enums;
using PowerSystem.SharedScripts;
using PowerSystem.Compute;
using ZdoWatcher;
using ZdoWatcher.ZdoWatcher.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace ValheimVehicles.Tests.PowerSystem;

[TestFixture]
[NonParallelizable]
public class PowerDataBridgesTests
{
  private static readonly FieldInfo ZdoPrefabField =
    typeof(ZDO).GetField("m_prefab", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoPositionField =
    typeof(ZDO).GetField("m_position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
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

  private static bool _isServer = true;
  private Harmony? _harmony;
  private readonly List<ZDO> _createdZdos = new();
  private Dictionary<ZDOID, ZDO>? _zdoObjectsById;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private Action<LogLevel, string>? _prevLogSink;
  private ConfigEntry<float>? _prevPylonRange;
  private ConfigEntry<float>? _prevMechRange;
  private string _tempCfgPath = string.Empty;
  private static uint _nextZdoId = 50000;

  [SetUp]
  public void SetUp()
  {
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };
    _prevPylonRange = PowerSystemConfig.PowerPylonRange;
    _prevMechRange = PowerSystemConfig.PowerMechanismRange;

    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_pwr_bridges_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    PowerSystemConfig.PowerPylonRange = cfg.Bind("PowerSystem", "PowerPylonRange", 42f);
    PowerSystemConfig.PowerMechanismRange = cfg.Bind("PowerSystem", "PowerMechanismRange", 14f);

    _isServer = true;
    _harmony = new Harmony($"PowerDataBridgesTests_{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(PowerDataBridgesTests), nameof(ZNet_IsServer_Prefix)));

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

    PowerNetworkController.PowerNetworkDataInstances.Clear();
    PowerConsumerData.ClearRegisteredConsumerBasePower();
  }

  [TearDown]
  public void TearDown()
  {
    PowerNetworkController.PowerNetworkDataInstances.Clear();
    PowerConsumerData.ClearRegisteredConsumerBasePower();

    foreach (var zdo in _createdZdos)
    {
      ZDOExtraData.Release(zdo, zdo.m_uid);
      _zdoObjectsById?.Remove(zdo.m_uid);
    }
    _createdZdos.Clear();

    ZNetInstanceField?.SetValue(null, _prevZNet);
    _harmony?.UnpatchAll(_harmony.Id);
    _harmony = null;
    ZdoManInstanceField?.SetValue(null, _prevZdoMan);
    _zdoObjectsById = null;

    PowerSystemConfig.PowerPylonRange = _prevPylonRange;
    PowerSystemConfig.PowerMechanismRange = _prevMechRange;
    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      File.Delete(_tempCfgPath);
    }

    LoggerProvider.FallbackLogSink = _prevLogSink;
  }

  private static bool ZNet_IsServer_Prefix(ref bool __result)
  {
    __result = _isServer;
    return false;
  }

  private ZDO CreateZdo(int prefabHash, Vector3 pos, long ownerUserId = 100L)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(ownerUserId, ++_nextZdoId);
    ZdoPrefabField.SetValue(zdo, prefabHash);
    ZdoPositionField.SetValue(zdo, pos);
    zdo.SetOwnerInternal(ownerUserId);
    if (_zdoObjectsById != null)
    {
      _zdoObjectsById[zdo.m_uid] = zdo;
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  [Test]
  public void PowerPrefabNames_GetStableHashCode_MatchesValheimAlgorithm()
  {
    Assert.That(PowerPrefabNames.GetStableHashCode(null), Is.EqualTo(0));
    Assert.That(PowerPrefabNames.GetStableHashCode(string.Empty), Is.EqualTo(0));

    var getStableHash = AccessTools.Method(
      AccessTools.TypeByName("StringExtensionMethods"),
      "GetStableHashCode",
      new[] { typeof(string) })!;
    Assert.That(getStableHash, Is.Not.Null);

    foreach (var name in PowerPrefabNames.AllCorePowerPrefabs)
    {
      Assert.That(
        PowerPrefabNames.GetStableHashCode(name),
        Is.EqualTo((int)getStableHash.Invoke(null, new object[] { name })!),
        $"Hash mismatch for {name}");
    }

    foreach (var name in new[] { "ValheimVehicles_Swivel", "ValheimVehicles_VehicleLand", "ValheimVehicles_WaterVehicleShip", "a", "ab" })
    {
      Assert.That(
        PowerPrefabNames.GetStableHashCode(name),
        Is.EqualTo((int)getStableHash.Invoke(null, new object[] { name })!),
        $"Hash mismatch for {name}");
    }
  }

  [Test]
  public void PowerConsumerData_RegisterConsumerBasePower_AndBuiltInVariants_Work()
  {
    PowerConsumerData.RegisterConsumerBasePower(0, () => 99f);
    PowerConsumerData.RegisterConsumerBasePower(123, null!);
    Assert.That(PowerConsumerData.GetVariant(0), Is.EqualTo(0f));

    Assert.That(PowerConsumerData.GetVariant(PowerPrefabNames.GetStableHashCode("ValheimVehicles_Swivel")),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.Swivel));
    Assert.That(PowerConsumerData.GetVariant(PowerPrefabNames.GetStableHashCode("ValheimVehicles_VehicleLand")),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.LandVehicleEngine));
    Assert.That(PowerConsumerData.GetVariant(PowerPrefabNames.GetStableHashCode("ValheimVehicles_WaterVehicleShip")),
      Is.EqualTo(PowerConsumerData.PowerConsumerBaseValues.WaterVehicleEngine));
    Assert.That(PowerConsumerData.GetVariant(-77777), Is.EqualTo(1f));

    const int customHash = 445566;
    PowerConsumerData.RegisterConsumerBasePower(customHash, () => 7.5f);
    Assert.That(PowerConsumerData.GetVariant(customHash), Is.EqualTo(7.5f));
  }

  [Test]
  public void PowerZdoDeltaWriter_SetDelta_WritesOnlyOnChangeAndGuardsInvalid()
  {
    PowerZdoDeltaWriter.SetDelta(null, "b", true);
    PowerZdoDeltaWriter.SetDelta(null, "i", 1);
    PowerZdoDeltaWriter.SetDelta(null, "f", 1f);
    PowerZdoDeltaWriter.SetDelta(null, "s", "x");

    var zdo = CreateZdo(1, Vector3.zero);
    var rev0 = zdo.DataRevision;

    PowerZdoDeltaWriter.SetDelta(zdo, "b", true);
    Assert.That(zdo.GetBool("b"), Is.True);
    var rev1 = zdo.DataRevision;
    PowerZdoDeltaWriter.SetDelta(zdo, "b", true);
    Assert.That(zdo.DataRevision, Is.EqualTo(rev1));

    PowerZdoDeltaWriter.SetDelta(zdo, "i", 42);
    Assert.That(zdo.GetInt("i"), Is.EqualTo(42));
    var rev2 = zdo.DataRevision;
    PowerZdoDeltaWriter.SetDelta(zdo, "i", 42);
    Assert.That(zdo.DataRevision, Is.EqualTo(rev2));

    PowerZdoDeltaWriter.SetDelta(zdo, "f", 3.5f);
    Assert.That(zdo.GetFloat("f"), Is.EqualTo(3.5f));
    var rev3 = zdo.DataRevision;
    PowerZdoDeltaWriter.SetDelta(zdo, "f", 3.5f);
    Assert.That(zdo.DataRevision, Is.EqualTo(rev3));

    PowerZdoDeltaWriter.SetDelta(zdo, "s", "alpha");
    Assert.That(zdo.GetString("s"), Is.EqualTo("alpha"));
    var rev4 = zdo.DataRevision;
    PowerZdoDeltaWriter.SetDelta(zdo, "s", "alpha");
    Assert.That(zdo.DataRevision, Is.EqualTo(rev4));

    Assert.That(rev1, Is.GreaterThan(rev0));
    Assert.That(rev4, Is.GreaterThan(rev3));
  }

  [Test]
  public void PowerSystemComputeDataBridge_ValidatesSyncsAndSavesSharedFields()
  {
    var zdo = CreateZdo(PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Storage_Eitr), new Vector3(1f, 2f, 3f), ownerUserId: 999L);
    zdo.Set(PowerZdoVars.PowerSystem_IsActive, false);
    zdo.Set(PowerZdoVars.PowerSystem_NetworkId, "net_alpha");
    zdo.Set(PowerZdoVars.PowerSystem_SharingMode, (int)PowerSharingMode.Shared);
    zdo.Set(PowerZdoVars.PowerSystem_Channel, "  ChA  ");
    zdo.Set(PowerZdoVars.MBParentIdKey, 55);

    var data = new PowerStorageData(zdo);
    Assert.That(data.IsActive, Is.False);
    Assert.That(data.NetworkId, Is.EqualTo("net_alpha"));
    Assert.That(data.SharingMode, Is.EqualTo(PowerSharingMode.Shared));
    Assert.That(data.Channel, Is.EqualTo("ChA"));
    Assert.That(data.VehicleId, Is.EqualTo(55));
    Assert.That(data.Position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
    Assert.That(data.ConnectionRange, Is.EqualTo(14f));

    // Pylon range & invalid sharing mode fallback
    zdo.Set(PowerZdoVars.PowerSystem_SharingMode, 999);
    data.OnSharedConfigSync(isPylon: true);
    Assert.That(data.SharingMode, Is.EqualTo(PowerSharingMode.VehicleInternalOnly));
    Assert.That(data.ConnectionRange, Is.EqualTo(42f));

    // HandleNetworkIdUpdate claims ownership and writes key
    data.HandleNetworkIdUpdate("net_beta");
    Assert.That(zdo.GetString(PowerZdoVars.PowerSystem_NetworkId), Is.EqualTo("net_beta"));
    Assert.That(zdo.IsOwner(), Is.True);

    // OnSharedConfigSave writes dirty IsActive, NetworkId (when empty/unassigned), SharingMode, Channel
    data.SetActive(true);
    data.SetSharingMode(PowerSharingMode.Shared);
    data.SetChannel("Grid2");
    data.SetNetworkId(PowerSystemComputeData.NetworkIdUnassigned);
    data.OnSharedConfigSave();

    Assert.That(zdo.GetBool(PowerZdoVars.PowerSystem_IsActive), Is.True);
    Assert.That(zdo.GetInt(PowerZdoVars.PowerSystem_SharingMode), Is.EqualTo((int)PowerSharingMode.Shared));
    Assert.That(zdo.GetString(PowerZdoVars.PowerSystem_Channel), Is.EqualTo("Grid2"));
    Assert.That(zdo.GetString(PowerZdoVars.PowerSystem_NetworkId), Is.EqualTo(PowerSystemComputeData.NetworkIdUnassigned));

    // Temp network ID is skipped on save
    data.SetNetworkId("temp_net");
    data.OnSharedConfigSave();
    Assert.That(zdo.GetString(PowerZdoVars.PowerSystem_NetworkId), Is.EqualTo(PowerSystemComputeData.NetworkIdUnassigned));

    // Exception inside WithIsValidCheck flips IsValid to false
    data.WithIsValidCheck(_ => throw new InvalidOperationException("boom"));
    Assert.That(data.IsValid, Is.False);
  }

  [Test]
  public void PowerConsumerDataBridge_LoadSaveAndCanRunCheck_Work()
  {
    var swivelHash = PowerPrefabNames.GetStableHashCode("ValheimVehicles_Swivel");
    var zdo = CreateZdo(swivelHash, Vector3.zero);
    zdo.Set(PowerZdoVars.PowerSystem_NetworkId, "net_cons");
    zdo.Set(PowerZdoVars.PowerSystem_IsDemanding, true);
    zdo.Set(PowerZdoVars.PowerSystem_Intensity_Level, (int)PowerIntensityLevel.Medium);

    var data = new PowerConsumerData(zdo);
    Assert.That(data.IsDemanding, Is.True);
    Assert.That(data.PowerIntensityLevel, Is.EqualTo(PowerIntensityLevel.Medium));

    // Missing network data defaults to runnable
    Assert.That(data.HandleCanRunConsumerForDeltaTime(1f), Is.True);

    PowerNetworkController.UpdateNetworkPowerData("net_cons", new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerSupply = 2f
    });
    Assert.That(data.HandleCanRunConsumerForDeltaTime(1f), Is.False);
    PowerNetworkController.UpdateNetworkPowerData("net_cons", new PowerSystemSimulator.PowerSystemDisplayData
    {
      NetworkPowerSupply = 50f
    });
    Assert.That(data.HandleCanRunConsumerForDeltaTime(1f), Is.True);

    data.UpdateBasePowerConsumption();
    data.SetPowerIntensity(PowerIntensityLevel.High);
    data.SetDemandState(false);
    data.OnSaveZDOSync();

    Assert.That(zdo.GetFloat(PowerZdoVars.PowerSystem_BasePowerConsumption), Is.EqualTo(data.BasePowerConsumption));
    Assert.That(zdo.GetInt(PowerZdoVars.PowerSystem_Intensity_Level), Is.EqualTo((int)PowerIntensityLevel.High));
    Assert.That(zdo.GetBool(PowerZdoVars.PowerSystem_IsDemanding), Is.False);
  }

  [Test]
  public void PowerSourceAndStorageDataBridges_LoadSaveAndClaimOwnershipOnServer()
  {
    var sourceHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Source_Eitr);
    var srcZdo = CreateZdo(sourceHash, Vector3.zero, ownerUserId: 999L);
    srcZdo.Set(PowerZdoVars.PowerSystem_Fuel, 12f);
    srcZdo.Set(PowerZdoVars.PowerSystem_StoredFuelCapacity, 80f);
    srcZdo.Set(PowerZdoVars.PowerSystem_FuelOutputRate, 25f);

    var srcData = new PowerSourceData(srcZdo);
    Assert.That(srcData.Fuel, Is.EqualTo(12f));
    // Note: PowerSourceData(zdo) calls OnPropertiesUpdate() after Load(), resetting FuelCapacity & OutputRate to defaults.
    Assert.That(srcData.FuelCapacity, Is.EqualTo(PowerSourceData.FuelCapacityDefault));
    Assert.That(srcData.OutputRate, Is.EqualTo(PowerSourceData.OutputRateDefault));

    srcData.SetRunning(true);
    srcData.AddFuel(8f);
    srcData.MarkDirty(PowerZdoVars.PowerSystem_FuelOutputRate);
    srcData.OnSaveZDOSync();

    Assert.That(ZNet.instance != null && ZNet.instance.IsServer(), Is.True);
    Assert.That(srcZdo.IsOwner(), Is.True);
    Assert.That(srcZdo.GetBool(PowerZdoVars.PowerSystem_IsRunning), Is.True);
    Assert.That(srcZdo.GetFloat(PowerZdoVars.PowerSystem_Fuel), Is.EqualTo(20f));
    Assert.That(srcZdo.GetFloat(PowerZdoVars.PowerSystem_FuelOutputRate), Is.EqualTo(PowerSourceData.OutputRateDefault));

    var storageHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Storage_Eitr);
    var stZdo = CreateZdo(storageHash, Vector3.zero, ownerUserId: 999L);
    stZdo.Set(PowerZdoVars.PowerSystem_Energy, 150f);
    stZdo.Set(PowerZdoVars.PowerSystem_EnergyCapacity, 500f);

    var stData = new PowerStorageData(stZdo);
    Assert.That(stData.Energy, Is.EqualTo(150f));
    Assert.That(stData.EnergyCapacity, Is.EqualTo(500f));

    stData.SetCapacity(300f);
    stData.SetEnergy(275f);
    stData.OnSaveZDOSync();

    Assert.That(stZdo.IsOwner(), Is.True);
    Assert.That(stZdo.GetFloat(PowerZdoVars.PowerSystem_Energy), Is.EqualTo(275f));
    Assert.That(stZdo.GetFloat(PowerZdoVars.PowerSystem_EnergyCapacity), Is.EqualTo(300f));
  }

  [Test]
  public void ResolveWorldPosition_NullOrInvalid_ReturnsZero()
  {
    Assert.That(PowerSystemComputeData.ResolveWorldPosition(null), Is.EqualTo(Vector3.zero));
  }

  [Test]
  public void ResolveWorldPosition_NonVehiclePiece_ReturnsZdoPosition()
  {
    var drainHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
    var expected = new Vector3(12f, 3f, -7f);
    var zdo = CreateZdo(drainHash, expected);

    Assert.That(PowerSystemComputeData.ResolveWorldPosition(zdo), Is.EqualTo(expected));
  }

  [Test]
  public void ResolveWorldPosition_VehicleMountedWithStampedOrigin_ReconstructsFromParentAndLocalOffset()
  {
    var prevWatch = ZdoWatchController.Instance;
    try
    {
      var watchController = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(watchController, new IntPtr(1));
      var registryField = typeof(ZdoWatchController).GetField("_registry", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var registry = new PersistentIdRegistry();
      registryField.SetValue(watchController, registry);
      ZdoWatchController.Instance = watchController;

      var vehiclePos = new Vector3(100f, 30f, 200f);
      var vehicleRot = Quaternion.Euler(0f, 90f, 0f);
      var parentZdo = CreateZdo("ValheimVehicles_WaterVehicleShip".GetStableHashCode(), vehiclePos);
      parentZdo.SetRotation(vehicleRot);
      var vehicleId = 4242;
      registry.Register(vehicleId, parentZdo.m_uid);

      var drainHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
      // Simulate VehiclePiecesController.ForceUpdateAllPiecePositions stamping piece ZDO to vehicle origin.
      var plateZdo = CreateZdo(drainHash, vehiclePos);
      var localOffset = new Vector3(3f, 1.5f, -2f);
      plateZdo.Set(PowerZdoVars.MBParentIdKey, vehicleId);
      plateZdo.Set(PowerZdoVars.MBPositionHash, localOffset);

      var expectedWorld = vehiclePos + vehicleRot * localOffset;
      var resolved = PowerSystemComputeData.ResolveWorldPosition(plateZdo);
      Assert.That(Vector3.Distance(resolved, expectedWorld), Is.LessThan(0.001f));

      var conduitData = new PowerConduitData(plateZdo);
      Assert.That(Vector3.Distance(conduitData.Position, expectedWorld), Is.LessThan(0.001f));
    }
    finally
    {
      ZdoWatchController.Instance = prevWatch;
    }
  }

  [Test]
  public void ResolveWorldPosition_VehicleMountedMissingLocalOffset_FallsBackToZdoPosition()
  {
    var prevWatch = ZdoWatchController.Instance;
    try
    {
      var watchController = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(watchController, new IntPtr(1));
      var registryField = typeof(ZdoWatchController).GetField("_registry", BindingFlags.Instance | BindingFlags.NonPublic)!;
      var registry = new PersistentIdRegistry();
      registryField.SetValue(watchController, registry);
      ZdoWatchController.Instance = watchController;

      var vehiclePos = new Vector3(50f, 10f, 60f);
      var parentZdo = CreateZdo("ValheimVehicles_WaterVehicleShip".GetStableHashCode(), vehiclePos);
      const int vehicleId = 4243;
      registry.Register(vehicleId, parentZdo.m_uid);

      var drainHash = PowerPrefabNames.GetStableHashCode(PowerPrefabNames.Mechanism_Power_Conduit_Drain_Plate);
      var platePos = new Vector3(52f, 11f, 63f);
      var plateZdo = CreateZdo(drainHash, platePos);
      plateZdo.Set(PowerZdoVars.MBParentIdKey, vehicleId);

      Assert.That(PowerSystemComputeData.ResolveWorldPosition(plateZdo), Is.EqualTo(platePos));
    }
    finally
    {
      ZdoWatchController.Instance = prevWatch;
    }
  }
}
