using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NUnit.Framework;
using NUnity;
using PowerSystem.Components;
using PowerSystem.Compute;
using PowerSystem.Config;
using PowerSystem.Enums;
using PowerSystem.Integrations;
using PowerSystem.Patches;
using PowerSystem.Prefabs;
using PowerSystem.RPC;
using PowerSystem.Services;
using PowerSystem.SharedScripts;
using PowerSystem.UI;
using UnityEngine;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerShieldBridgesRpcAndRemoteTests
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
  private static readonly FieldInfo? ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
  private static readonly FieldInfo? PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

  private static bool _isServer = true;
  private static bool _isDedicated;
  private static int _routedInvocations;
  private static readonly Dictionary<string, Action<long, ZPackage>> RoutedHandlers = new();

  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;
  private readonly List<ZDO> _createdZdos = new();
  private Dictionary<ZDOID, ZDO>? _zdoObjectsById;
  private object? _prevZNet;
  private object? _prevZdoMan;
  private object? _prevRouted;
  private object? _prevPlayer;
  private Action<LogLevel, string>? _prevLogSink;
  private string _tempCfgPath = string.Empty;
  private static uint _nextId = 90000;

  [SetUp]
  public void SetUp()
  {
    _prevLogSink = LoggerProvider.FallbackLogSink;
    LoggerProvider.FallbackLogSink = (_, _) => { };

    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _unity.UseModule(new UnityRenderingHarnessModule());
    _unity.UseModule(new UnityMeshHarnessModule());
    _unity.RegisterProperty<Collider, bool>(nameof(Collider.enabled), true);
    _unity.RegisterProperty<MeshCollider, Mesh?>(nameof(MeshCollider.sharedMesh), null);
    _unity.RegisterProperty<MeshCollider, bool>(nameof(MeshCollider.convex), false);

    _isServer = true;
    _isDedicated = false;
    _routedInvocations = 0;
    RoutedHandlers.Clear();

    PowerRpcManager.ResetForTests();
    PowerRuntimeHost.Reset();
    PowerShieldEmitterBridge.ResetMaterialCacheForTests();
    PowerShieldGeneratorBridge.Instances.Clear();
    PowerShieldEmitterBridge.Instances.Clear();
    PowerShieldRemotePatches.OnShieldRemoteActivated = null;
    if (PowerSettingsUIPanel.Instance != null)
    {
      UnityEngine.Object.DestroyImmediate(PowerSettingsUIPanel.Instance.gameObject);
    }

    _harmony = new Harmony($"PowerShieldTests_{Guid.NewGuid():N}");
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetIsServer)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZNet), nameof(ZNet.IsDedicated)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetIsDedicated)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetServerPeerId)));
    _harmony.Patch(
      AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC), new[] { typeof(long), typeof(string), typeof(object[]) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(InvokeRouted)));
    var regMethod = AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.Register), new[] { typeof(string), typeof(Action<long, ZPackage>) });
    if (regMethod != null && !regMethod.IsGenericMethodDefinition)
    {
      _harmony.Patch(regMethod, prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(RegisterRouted)));
    }
    _harmony.Patch(
      AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(SkipCoroutine)));
    _harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.IgnoreCollision), new[] { typeof(Collider), typeof(Collider), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(Skip)));
    _harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(EmptyOverlapSphere)));
    _harmony.Patch(
      AccessTools.Method(typeof(PowerSettingsUIPanel), "EnsurePanelCreated"),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(FakeEnsurePanelCreated)));
    _harmony.Patch(
      AccessTools.Method(typeof(PowerSettingsUIPanel), "OpenForZdo"),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(Skip)));

    if (ZNetInstanceField != null)
    {
      _prevZNet = ZNetInstanceField.GetValue(null);
      var znet = (ZNet)RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
      typeof(UnityEngine.Object)
        .GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
        ?.SetValue(znet, new IntPtr(1));
      typeof(ZNet)
        .GetField("m_peers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?.SetValue(znet, new List<ZNetPeer>());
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

    if (ZRoutedInstanceField != null)
    {
      _prevRouted = ZRoutedInstanceField.GetValue(null);
      var routed = new ZRoutedRpc(server: true);
      ZRoutedInstanceField.SetValue(null, routed);
    }

    if (PlayerLocalField != null)
    {
      _prevPlayer = PlayerLocalField.GetValue(null);
      PlayerLocalField.SetValue(null, null);
    }

    (typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as HashSet<string>)?.Clear();
    _tempCfgPath = Path.Combine(Path.GetTempPath(), $"vv_shield_tests_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempCfgPath, false) { SaveOnConfigSet = false };
    new PowerSystemConfig().OnBindConfig(cfg);
    PowerSystemClusterManager.Init();
    PowerRpcManager.RegisterAllRPCs();
  }

  [TearDown]
  public void TearDown()
  {
    PowerShieldRemotePatches.OnShieldRemoteActivated = null;
    if (PowerSettingsUIPanel.Instance != null)
    {
      UnityEngine.Object.DestroyImmediate(PowerSettingsUIPanel.Instance.gameObject);
    }
    PowerShieldGeneratorBridge.Instances.Clear();
    PowerShieldEmitterBridge.Instances.Clear();
    PowerShieldEmitterBridge.ResetMaterialCacheForTests();
    PowerRuntimeHost.Reset();
    PowerRpcManager.ResetForTests();
    (typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as HashSet<string>)?.Clear();

    foreach (var zdo in _createdZdos)
    {
      PowerSystemRegistry.Unregister(zdo);
      ZDOExtraData.Release(zdo, zdo.m_uid);
      _zdoObjectsById?.Remove(zdo.m_uid);
    }
    _createdZdos.Clear();

    PowerSystemClusterManager._networks.Clear();
    PowerSystemClusterManager.ResetPowerNetworkSimDataCache();

    ZNetInstanceField?.SetValue(null, _prevZNet);
    ZdoManInstanceField?.SetValue(null, _prevZdoMan);
    ZRoutedInstanceField?.SetValue(null, _prevRouted);
    PlayerLocalField?.SetValue(null, _prevPlayer);

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
    LoggerProvider.FallbackLogSink = _prevLogSink;

    if (!string.IsNullOrEmpty(_tempCfgPath) && File.Exists(_tempCfgPath))
    {
      try { File.Delete(_tempCfgPath); } catch { }
    }
  }

  private static bool Skip() => false;
  private static bool GetIsServer(ref bool __result) { __result = _isServer; return false; }
  private static bool GetIsDedicated(ref bool __result) { __result = _isDedicated; return false; }
  private static bool GetServerPeerId(ref long __result) { __result = 1L; return false; }
  private static bool InvokeRouted() { _routedInvocations++; return false; }
  private static bool RegisterRouted(string __0, Action<long, ZPackage> __1) { RoutedHandlers[__0] = __1; return false; }
  private static bool SkipCoroutine(ref Coroutine? __result) { __result = null; return false; }
  private static bool EmptyOverlapSphere(ref Collider[] __result) { __result = Array.Empty<Collider>(); return false; }
  private static bool FakeEnsurePanelCreated() => false;

  private ZDO CreateZdo(string prefabName, Vector3 pos)
  {
    var zdo = new ZDO();
    zdo.m_uid = new ZDOID(100L, ++_nextId);
    ZdoPrefabField.SetValue(zdo, prefabName.GetStableHashCode());
    ZdoPositionField.SetValue(zdo, pos);
    zdo.SetOwner(100L);
    _zdoObjectsById![zdo.m_uid] = zdo;
    _createdZdos.Add(zdo);
    return zdo;
  }

  [Test]
  public void ModUtilsConstants_ExposeAllShieldPrefabsAndZdoKeys()
  {
    Assert.Multiple(() =>
    {
      Assert.That(PowerPrefabNames.AllShieldPrefabs, Has.Length.EqualTo(6));
      Assert.That(PowerZdoVars.AllShieldZdoKeys, Has.Length.EqualTo(12));
      Assert.That(PowerZdoVars.IsShieldZdoKey(PowerZdoVars.PowerSystem_ShieldHealth), Is.True);
      Assert.That(PowerZdoVars.IsShieldZdoKey("UnknownKey"), Is.False);
      Assert.That(PowerZdoVars.IsShieldZdoKey(null), Is.False);
    });
  }

  [Test]
  public void ZdoDataBridgesAndClusterManager_RegisterSaveLoadAndBuildSimData()
  {
    var storageZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Storage_Eitr, Vector3.zero);
    var genZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Generator, new Vector3(2f, 0f, 0f));
    var domeZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, new Vector3(4f, 0f, 0f));
    var rect4Zdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4, new Vector3(5f, 0f, 0f));
    var rect8Zdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8, new Vector3(6f, 0f, 0f));
    var customZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom, new Vector3(7f, 0f, 0f));

    PowerSystemClusterManager.RegisterPowerData(storageZdo);
    PowerSystemClusterManager.RegisterPowerData(genZdo);
    PowerSystemClusterManager.RegisterPowerData(domeZdo);
    PowerSystemClusterManager.RegisterPowerData(rect4Zdo);
    PowerSystemClusterManager.RegisterPowerData(rect8Zdo);
    PowerSystemClusterManager.RegisterPowerData(customZdo);

    Assert.That(PowerSystemRegistry.GetAllShieldGenerators(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllShieldEmitters(), Has.Count.EqualTo(4));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerShieldGeneratorData>(), Has.Count.EqualTo(1));
    Assert.That(PowerSystemRegistry.GetAllOfType<PowerShieldEmitterData>(), Has.Count.EqualTo(4));

    // Mutate and save generator & emitter ZDO keys, then reload from fresh bridge instances.
    Assert.That(PowerSystemRegistry.TryGetData<PowerShieldGeneratorData>(genZdo, out var genData), Is.True);
    genData!.SetTransferRate(42f);
    genData.Save();
    var reloadedGen = new PowerShieldGeneratorData(genZdo);
    Assert.That(reloadedGen.TransferRatePerSecond, Is.EqualTo(42f));

    Assert.That(PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(domeZdo, out var domeData), Is.True);
    domeData!.SetUserEnabled(false);
    domeData.SetConfiguredRadius(18f);
    domeData.SetPanelDimensions(6f, 7f);
    domeData.SetCustomHullSurfaceArea(180f);
    domeData.SetAttackMode(PowerShieldAttackMode.AllowInteriorAttacks);
    domeData.Health = 321f;
    domeData.MarkDirty(PowerZdoVars.PowerSystem_ShieldHealth);
    domeData.CooldownRemainingSeconds = 45f;
    domeData.MarkDirty(PowerZdoVars.PowerSystem_ShieldCooldownRemaining);
    domeData.MarkDirty(PowerZdoVars.PowerSystem_ShieldType);
    domeData.MarkDirty(PowerZdoVars.PowerSystem_ShieldMaxHealth);
    domeData.MarkDirty(PowerZdoVars.PowerSystem_ShieldState);
    domeData.Save();

    var reloadedDome = new PowerShieldEmitterData(domeZdo);
    Assert.Multiple(() =>
    {
      Assert.That(reloadedDome.IsUserEnabled, Is.False);
      Assert.That(reloadedDome.ConfiguredRadius, Is.EqualTo(18f));
      Assert.That(reloadedDome.PanelWidth, Is.EqualTo(6f));
      Assert.That(reloadedDome.PanelHeight, Is.EqualTo(7f));
      Assert.That(reloadedDome.CustomHullSurfaceArea, Is.EqualTo(180f));
      Assert.That(reloadedDome.AttackMode, Is.EqualTo(PowerShieldAttackMode.AllowInteriorAttacks));
      Assert.That(reloadedDome.Health, Is.EqualTo(321f));
      Assert.That(reloadedDome.CooldownRemainingSeconds, Is.EqualTo(45f));
    });

    // Rebuild clusters & verify simulation data contains shield generator + all 4 emitters
    PowerSystemClusterManager.RebuildClusters(canWriteNetworkIds: true);
    var netId = genData.NetworkId;
    Assert.That(PowerSystemClusterManager.TryBuildPowerNetworkSimData(netId, out var simData, forceUpdate: true), Is.True);
    Assert.Multiple(() =>
    {
      Assert.That(simData.ShieldGenerators, Has.Count.EqualTo(1));
      Assert.That(simData.ShieldEmitters, Has.Count.EqualTo(4));
    });
  }

  [Test]
  public void ShieldGeneratorAndEmitterBridges_ExerciseFullLifecycleBarrierAndInteraction()
  {
    var genZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Generator, Vector3.zero);
    PowerSystemClusterManager.RegisterPowerData(genZdo);
    PowerSystemRegistry.TryGetData<PowerShieldGeneratorData>(genZdo, out var genData);

    var genGo = new GameObject("ShieldGen");
    var genBridge = genGo.AddComponent<PowerShieldGeneratorBridge>();
    genBridge.EnsureInitialized();
    genBridge.SetData(genData!);
    genBridge.OnEnable();

    Assert.Multiple(() =>
    {
      Assert.That(PowerShieldGeneratorBridge.Instances, Contains.Item(genBridge));
      Assert.That(genBridge.TransferRatePerSecond, Is.GreaterThan(0f));
      Assert.That(genBridge.GetHoverName(), Is.Not.Empty);
      Assert.That(genBridge.GetHoverText(), Does.Contain("Eitr/s"));
      Assert.That(genBridge.GetHoverOffset(), Is.EqualTo(0f));
      Assert.That(genBridge.UseItem(null!, null!), Is.False);
      Assert.That(genBridge.Interact(null!, hold: false, alt: false), Is.False);
    });

    ZDO? openedZdo = null;
    Action<ZDO, string> openHandler = (z, _) => openedZdo = z;
    PowerUIEvents.OpenPowerPieceRequested += openHandler;
    try
    {
      Assert.That(genBridge.Interact(null!, hold: true, alt: false), Is.True);
      Assert.That(openedZdo, Is.SameAs(genZdo));
    }
    finally
    {
      PowerUIEvents.OpenPowerPieceRequested -= openHandler;
    }

    // Now test Shield Emitter Bridge across Dome, 4x4, 8x8, and Custom convex hull
    var domeZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, new Vector3(2f, 0f, 0f));
    PowerSystemClusterManager.RegisterPowerData(domeZdo);
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(domeZdo, out var domeData);
    domeData!.StepSimulation(1f, 500f, 20f, 1, 0, 250f, out _);

    var emitterGo = new GameObject("ShieldEmitter");
    var emitterBridge = emitterGo.AddComponent<PowerShieldEmitterBridge>();
    emitterBridge.EnsureInitialized();
    emitterBridge.SetData(domeData);
    emitterBridge.OnEnable();

    Assert.Multiple(() =>
    {
      Assert.That(PowerShieldEmitterBridge.Instances, Contains.Item(emitterBridge));
      Assert.That(emitterBridge.IsBarrierDeployed, Is.True);
      Assert.That(emitterBridge.BarrierObject, Is.Not.Null);
      Assert.That(emitterBridge.BarrierObject!.activeSelf, Is.True);
      Assert.That(emitterBridge.CurrentMeshData, Is.Not.Null);
      Assert.That(emitterBridge.GetHoverName(), Does.Contain("Dome"));
      Assert.That(emitterBridge.GetHoverText(), Does.Contain("Radius"));
      Assert.That(emitterBridge.GetHoverOffset(), Is.EqualTo(0f));
      Assert.That(emitterBridge.UseItem(null!, null!), Is.False);
    });

    // Damage receiver test: BlockBothSides blocks interior hit; AllowInteriorAttacks allows interior hit
    var receiver = emitterBridge.BarrierObject!.GetComponent<PowerShieldBarrierReceiver>();
    Assert.That(receiver, Is.Not.Null);
    Assert.That(receiver!.GetDestructibleType(), Is.EqualTo(DestructibleType.Default));

    var healthBefore = domeData.Health;
    var exteriorHit = new HitData { m_point = new Vector3(12f, 0f, 0f), m_dir = Vector3.left };
    exteriorHit.m_damage.m_blunt = 100f;
    receiver.Damage(exteriorHit);
    Assert.That(domeData.Health, Is.LessThan(healthBefore));

    // Allow interior attacks -> interior hit ignored
    domeData.SetAttackMode(PowerShieldAttackMode.AllowInteriorAttacks);
    var healthAfterExterior = domeData.Health;
    var interiorHit = new HitData { m_point = new Vector3(0.5f, 0f, 0f), m_dir = Vector3.forward };
    interiorHit.m_damage.m_pierce = 80f;
    receiver.Damage(interiorHit);
    Assert.That(domeData.Health, Is.EqualTo(healthAfterExterior));

    // Switch emitter to 4x4, 8x8, and Custom (with VehicleHullPointsProvider) to verify mesh rebuilds
    domeData.ConfigureForType(PowerShieldType.Rectangle4x4);
    domeData.CurrentState = PowerShieldState.Active;
    emitterBridge.RefreshBarrierState(Time.time);
    Assert.That(emitterBridge.GetHoverName(), Does.Contain("4x4"));

    domeData.ConfigureForType(PowerShieldType.Rectangle8x8);
    domeData.CurrentState = PowerShieldState.Active;
    emitterBridge.RefreshBarrierState(Time.time);
    Assert.That(emitterBridge.GetHoverName(), Does.Contain("8x8"));

    PowerRuntimeHost.VehicleHullPointsProvider = _ => new List<Vector3>
    {
      new Vector3(-2f, -1f, -3f), new Vector3(2f, -1f, -3f),
      new Vector3(-2f, 2f, -3f), new Vector3(2f, 2f, -3f),
      new Vector3(-2f, -1f, 3f), new Vector3(2f, -1f, 3f),
      new Vector3(-2f, 2f, 3f), new Vector3(2f, 2f, 3f)
    };
    domeData.ConfigureForType(PowerShieldType.Custom);
    domeData.CurrentState = PowerShieldState.Active;
    emitterBridge.RequestRebuildCustomHull();
    Assert.That(emitterBridge.GetHoverName(), Does.Contain("Custom"));
    Assert.That(emitterBridge.CurrentMeshData!.FacePlanes.Length, Is.GreaterThanOrEqualTo(4));

    // Tap E toggles shield off
    Assert.That(emitterBridge.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(domeData.IsUserEnabled, Is.False);
    Assert.That(emitterBridge.BarrierObject!.activeSelf, Is.False);

    // FormatStateLabel covers all states including Overloaded
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(domeData), Is.Not.Empty);
    domeData.CooldownRemainingSeconds = 123f;
    domeData.CurrentState = PowerShieldState.Overloaded;
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(domeData), Does.Contain("123"));

    // Client_SyncActiveInstances updates shield bridges cleanly
    PowerNetworkControllerIntegration.Client_SyncActiveInstances();

    emitterBridge.Update();
    emitterBridge.OnDisable();
    genBridge.OnDisable();
    Assert.That(PowerShieldEmitterBridge.Instances, Is.Empty);
    Assert.That(PowerShieldGeneratorBridge.Instances, Is.Empty);
  }

  [Test]
  public void ShieldRemoteServiceAndPatches_ToggleBoundChannelAndAllowInteriorProjectiles()
  {
    var emitterZdo1 = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, new Vector3(5f, 0f, 0f));
    var emitterZdo2 = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_4x4, new Vector3(10f, 0f, 0f));
    var otherChannelZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_8x8, new Vector3(8f, 0f, 0f));
    var farZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, new Vector3(500f, 0f, 0f));

    PowerSystemClusterManager.RegisterPowerData(emitterZdo1);
    PowerSystemClusterManager.RegisterPowerData(emitterZdo2);
    PowerSystemClusterManager.RegisterPowerData(otherChannelZdo);
    PowerSystemClusterManager.RegisterPowerData(farZdo);

    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(emitterZdo1, out var e1);
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(emitterZdo2, out var e2);
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(otherChannelZdo, out var eOther);
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(farZdo, out var eFar);

    e1!.SetChannel("citadel");
    e2!.SetChannel("citadel");
    eOther!.SetChannel("outpost");
    eFar!.SetChannel("citadel");

    var remoteItem = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = PowerLocalization.Key_ShieldRemoteName }
    };

    Assert.Multiple(() =>
    {
      Assert.That(PowerShieldRemoteService.IsShieldRemoteItem(remoteItem), Is.True);
      Assert.That(PowerShieldRemoteService.IsShieldRemoteItem(null), Is.False);
      Assert.That(PowerShieldRemoteService.GetBoundChannel(remoteItem), Is.Empty);
    });

    PowerShieldRemoteService.SetBoundChannel(remoteItem, "  citadel  ");
    Assert.That(PowerShieldRemoteService.GetBoundChannel(remoteItem), Is.EqualTo("citadel"));
    Assert.That(PowerShieldRemoteService.FormatBoundChannelMessage("citadel"), Does.Contain("citadel"));

    // First toggle turns both in-range "citadel" shields OFF so player can re-enter
    var offResult = PowerShieldRemoteService.ActivateToggle(remoteItem, Vector3.zero);
    Assert.Multiple(() =>
    {
      Assert.That(offResult.AffectedCount, Is.EqualTo(2));
      Assert.That(offResult.NewEnabledState, Is.False);
      Assert.That(e1.IsUserEnabled, Is.False);
      Assert.That(e2.IsUserEnabled, Is.False);
      Assert.That(eOther.IsUserEnabled, Is.True, "Different channel must remain untouched.");
      Assert.That(eFar.IsUserEnabled, Is.True, "Out-of-range shield must remain untouched.");
    });

    // Second toggle turns them back ON
    var onResult = PowerShieldRemoteService.ActivateToggle(remoteItem, Vector3.zero);
    Assert.Multiple(() =>
    {
      Assert.That(onResult.AffectedCount, Is.EqualTo(2));
      Assert.That(onResult.NewEnabledState, Is.True);
      Assert.That(e1.IsUserEnabled, Is.True);
      Assert.That(e2.IsUserEnabled, Is.True);
    });

    // Non-matching channel returns 0 affected with friendly message
    PowerShieldRemoteService.SetBoundChannel(remoteItem, "empty_channel");
    var noneResult = PowerShieldRemoteService.ActivateToggle(remoteItem, Vector3.zero);
    Assert.That(noneResult.AffectedCount, Is.EqualTo(0));
    Assert.That(noneResult.Message, Is.Not.Empty);

    // Projectile interior pass-through patch test
    var emitterGo = new GameObject("ProjShield");
    var bridge = emitterGo.AddComponent<PowerShieldEmitterBridge>();
    bridge.EnsureInitialized();
    e1.StepSimulation(1f, 500f, 20f, 1, 0, 250f, out _);
    e1.SetAttackMode(PowerShieldAttackMode.AllowInteriorAttacks);
    bridge.SetData(e1);

    var projGo = new GameObject("Arrow");
    var projectile = (Projectile)RuntimeHelpers.GetUninitializedObject(typeof(Projectile));
    _unity.Registry.RegisterComponent(projGo, projectile);
    projectile.m_startPoint = Vector3.zero; // inside shield at (0,0,0)

    var allowInside = PowerShieldRemotePatches.Projectile_OnHit_Prefix(projectile, bridge.BarrierCollider!, Vector3.forward, false);
    Assert.That(allowInside, Is.False, "Interior projectile should skip hitting barrier when AllowInteriorAttacks is set.");

    projectile.m_startPoint = new Vector3(40f, 0f, 0f); // outside shield
    var allowOutside = PowerShieldRemotePatches.Projectile_OnHit_Prefix(projectile, bridge.BarrierCollider!, Vector3.forward, false);
    Assert.That(allowOutside, Is.True, "Exterior projectile must still hit shield barrier.");
  }

  [Test]
  public void ShieldRpcClientAndServerPaths_AndUiDraftState_WorkEndToEnd()
  {
    var zdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, Vector3.zero);
    PowerSystemClusterManager.RegisterPowerData(zdo);
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(zdo, out var data);
    data!.StepSimulation(1f, 500f, 20f, 1, 0, 250f, out _);

    // Test PowerSettingsUIPanel shield draft helpers directly
    var uiGo = new GameObject("PowerSettingsUI");
    var panel = uiGo.AddComponent<PowerSettingsUIPanel>();
    panel.LoadShieldDraftFromZdo(zdo);
    Assert.That(panel.HasShieldEmitterDraft, Is.True);

    panel.AdjustDraftShieldRadius(4f);
    panel.AdjustDraftShieldPanelSize(2f, 3f);
    panel.ToggleDraftShieldEnabled();
    panel.SetDraftShieldAttackMode(PowerShieldAttackMode.AllowInteriorAttacks);
    Assert.Multiple(() =>
    {
      Assert.That(panel.DraftShieldRadius, Is.EqualTo(12f));
      Assert.That(panel.DraftShieldWidth, Is.EqualTo(6f));
      Assert.That(panel.DraftShieldHeight, Is.EqualTo(7f));
      Assert.That(panel.DraftShieldEnabled, Is.False);
      Assert.That(panel.DraftShieldAttackMode, Is.EqualTo(PowerShieldAttackMode.AllowInteriorAttacks));
    });

    // Test server RPC update settings & toggle
    PowerShieldRPC.Request_UpdateShieldSettings(zdo.m_uid, 14f, 6f, 8f, PowerShieldAttackMode.AllowInteriorAttacks);
    PowerShieldRPC.Request_ToggleShield(zdo.m_uid, true);
    Assert.Multiple(() =>
    {
      Assert.That(data.ConfiguredRadius, Is.EqualTo(14f));
      Assert.That(data.PanelWidth, Is.EqualTo(6f));
      Assert.That(data.PanelHeight, Is.EqualTo(8f));
      Assert.That(data.AttackMode, Is.EqualTo(PowerShieldAttackMode.AllowInteriorAttacks));
      Assert.That(data.IsUserEnabled, Is.True);
    });

    // Client path sends routed RPCs & performs optimistic local updates
    _isServer = false;
    _routedInvocations = 0;
    PowerShieldRPC.Request_ToggleShield(zdo.m_uid, false);
    PowerShieldRPC.Request_UpdateShieldSettings(zdo.m_uid, 10f, 5f, 5f, PowerShieldAttackMode.BlockBothSides);
    PowerShieldRPC.Request_DamageShield(zdo.m_uid, 50f, Vector3.forward);
    var clientRemoteCount = PowerShieldRPC.Request_RemoteToggleChannel(Vector3.zero, 50f, string.Empty, true);
    Assert.Multiple(() =>
    {
      Assert.That(_routedInvocations, Is.GreaterThanOrEqualTo(4));
      Assert.That(clientRemoteCount, Is.EqualTo(1));
      Assert.That(data.IsUserEnabled, Is.True);
    });

    // Exercise PowerShieldComponent events directly
    var compGo = new GameObject("ShieldComp");
    var comp = compGo.AddComponent<PowerShieldEmitterComponent>();
    var damagedEvents = 0;
    var overloadEvents = 0;
    comp.OnShieldDamaged += _ => damagedEvents++;
    comp.OnShieldOverloaded += () => overloadEvents++;
    data.CurrentState = PowerShieldState.Active;
    data.Health = 100f;
    comp.SetData(data);
    Assert.Multiple(() =>
    {
      Assert.That(comp.IsActive, Is.True);
      Assert.That(comp.ShieldType, Is.EqualTo(PowerShieldType.Dome));
      Assert.That(comp.CurrentState, Is.EqualTo(PowerShieldState.Active));
    });
    comp.ApplyDamage(150f, Vector3.up, 10f);
    Assert.That(damagedEvents, Is.EqualTo(1));
    Assert.That(overloadEvents, Is.EqualTo(1));

    // Null Data guard on PowerShieldEmitterComponent & PowerShieldGeneratorComponent properties
    typeof(PowerShieldEmitterComponent)
      .GetField("m_data", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(comp, null);
    var nullDataHit = comp.ApplyDamage(25f, Vector3.zero, 11f);
    Assert.Multiple(() =>
    {
      Assert.That(nullDataHit.Absorbed, Is.False);
      Assert.That(nullDataHit.OverflowDamage, Is.EqualTo(25f));
      Assert.That(comp.IsActive, Is.False);
      Assert.That(comp.ShieldType, Is.EqualTo(PowerShieldType.Dome));
      Assert.That(comp.CurrentState, Is.EqualTo(PowerShieldState.Unpowered));
    });

    var genCompGo = new GameObject("ShieldGenComp");
    var genComp = genCompGo.AddComponent<PowerShieldGeneratorComponent>();
    var genData = new PowerShieldGeneratorData();
    genComp.SetData(genData);
    Assert.Multiple(() =>
    {
      Assert.That(genComp.IsActive, Is.True);
      Assert.That(genComp.TransferRatePerSecond, Is.EqualTo(genData.GetEffectiveTransferRatePerSecond()));
    });
  }

  [Test]
  public void ShieldEmitterBridge_CoversMaterialResolutionOneWayExitColliderScanAndOnDestroy()
  {
    var emitterGo = new GameObject("FullBridgeEmitter");
    var emitter = emitterGo.AddComponent<PowerShieldEmitterBridge>();
    emitter.EnsureInitialized();

    // Standalone (no ZDO) data exercises local ApplyDamage path & FormatStateLabel all states
    var data = new PowerShieldEmitterData();
    data.ConfigureForType(PowerShieldType.Dome);
    data.StepSimulation(1f, 500f, 20f, 1, 0, 250f, out _);
    emitter.SetData(data);

    // Custom material provider path
    var shader = Shader.Find("Custom/PowerShield");
    var customMat = new Material(shader);
    PowerSystemConfig.Shield_UseValheimBubbleMaterialFirst.Value = false;
    PowerRuntimeHost.ShieldMaterialProvider = () => customMat;
    PowerShieldEmitterBridge.ResetMaterialCacheForTests();
    emitter.ApplyResolvedMaterial();
    Assert.That(PowerShieldEmitterBridge.ResolveShieldMaterial(), Is.SameAs(customMat));

    // Local (no ZDO) impact damage + visual update
    var hpBefore = data.Health;
    emitter.ReceiveImpactDamage(50f, Vector3.forward);
    Assert.That(data.Health, Is.LessThan(hpBefore));

    // Hold E without valid ZDO returns false; with valid ZDO opens UI (debounced on repeat)
    Assert.That(emitter.Interact(null!, hold: true, alt: false), Is.False);
    var zdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, Vector3.zero);
    data.zdo = zdo;
    Assert.That(emitter.Interact(null!, hold: true, alt: false), Is.True);
    Assert.That(emitter.Interact(null!, hold: true, alt: false), Is.True); // debounce path

    // One-way exit with local Player collider across Dome, Rectangle4x4, and Custom
    var playerGo = new GameObject("LocalPlayer");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    var playerCollider = playerGo.AddComponent<BoxCollider>();
    PlayerLocalField?.SetValue(null, player);

    // Inside dome near boundary -> collision ignored to allow exit
    playerGo.transform.position = new Vector3(data.EffectiveRadius - 0.5f, 0f, 0f);
    emitter.UpdateLocalPlayerOneWayExit();
    // Outside dome far away -> collision restored
    playerGo.transform.position = new Vector3(data.EffectiveRadius + 10f, 0f, 0f);
    emitter.UpdateLocalPlayerOneWayExit();

    // Rectangle4x4 boundary check
    data.ConfigureForType(PowerShieldType.Rectangle4x4);
    data.CurrentState = PowerShieldState.Active;
    emitter.RefreshBarrierState(Time.time);
    playerGo.transform.position = new Vector3(0f, 0f, -0.5f);
    emitter.UpdateLocalPlayerOneWayExit();
    data.SetPanelDimensions(5f, 6f);
    Assert.That(emitter.NeedsMeshRebuild(), Is.True);
    emitter.RefreshBarrierState(Time.time);

    // Custom convex hull standalone collider-scan path (VehicleHullPointsProvider = null)
    PowerRuntimeHost.VehicleHullPointsProvider = null;
    var wallGo = new GameObject("BaseWall");
    var wallCol = wallGo.AddComponent<BoxCollider>();
    _unity.RegisterProperty<Collider, Bounds>(nameof(Collider.bounds), new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f)));
    _unity.RegisterProperty<Collider, bool>(nameof(Collider.isTrigger), false);
    _harmony.Patch(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphere), new[] { typeof(Vector3), typeof(float) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(SingleWallOverlapSphere)));
    _singleWallCollider = wallCol;
    data.ConfigureForType(PowerShieldType.Custom);
    data.CurrentState = PowerShieldState.Active;
    emitter.RequestRebuildCustomHull();
    playerGo.transform.position = new Vector3(1.5f, 0f, 0f);
    emitter.UpdateLocalPlayerOneWayExit();
    _singleWallCollider = null;

    // FormatStateLabel all branches
    data.CooldownRemainingSeconds = 0f;
    data.CurrentState = PowerShieldState.Active;
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(data), Is.Not.Empty);
    data.CurrentState = PowerShieldState.Disabled;
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(data), Is.Not.Empty);
    data.CurrentState = PowerShieldState.Unpowered;
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(data), Is.Not.Empty);
    data.CurrentState = PowerShieldState.Overloaded;
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(data), Is.Not.Empty);
    Assert.That(PowerShieldEmitterBridge.FormatStateLabel(null!), Is.Empty);

    // OnDestroy cleans up runtime mesh & ignored player collision
    typeof(PowerShieldEmitterBridge)
      .GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.Invoke(emitter, null);

    // Cover TryResolveValheimShieldBubbleMaterial with ZNetScene piece_shieldgenerator prefab
    PowerShieldEmitterBridge.ResetMaterialCacheForTests();
    PowerSystemConfig.Shield_UseValheimBubbleMaterialFirst.Value = true;
    var vanillaMat = new Material(Shader.Find("Standard"));
    var vanillaPrefab = new GameObject("piece_shieldgenerator");
    var domeGo = new GameObject("dome");
    domeGo.transform.SetParent(vanillaPrefab.transform, false);
    var domeMr = domeGo.AddComponent<MeshRenderer>();
    domeMr.sharedMaterial = vanillaMat;
    var vanillaSg = (ShieldGenerator)RuntimeHelpers.GetUninitializedObject(typeof(ShieldGenerator));
    _unity.Registry.RegisterComponent(vanillaPrefab, vanillaSg);
    vanillaSg.m_shieldDome = domeGo;

    var znetSceneField = typeof(ZNetScene).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
      ?? typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    var prevScene = znetSceneField?.GetValue(null);
    var fakeScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(fakeScene, new IntPtr(1));
    _mockVanillaShieldPrefab = vanillaPrefab;
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.GetPrefab), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockVanillaPrefab)));
    znetSceneField?.SetValue(null, fakeScene);
    try
    {
      Assert.That(PowerShieldEmitterBridge.ResolveShieldMaterial(), Is.SameAs(vanillaMat));
      // Cached hit on second call
      Assert.That(PowerShieldEmitterBridge.ResolveShieldMaterial(), Is.SameAs(vanillaMat));
    }
    finally
    {
      znetSceneField?.SetValue(null, prevScene);
      _mockVanillaShieldPrefab = null;
      PowerShieldEmitterBridge.ResetMaterialCacheForTests();
    }

    // Cover pre-existing barrier child reuse, local non-ZDO tap toggle, Custom radius rebuild, and null Data guards
    var prebuiltGo = new GameObject("PrebuiltEmitter");
    var existingChild = new GameObject("ValheimVehicles_ShieldBarrier");
    existingChild.transform.SetParent(prebuiltGo.transform, false);
    var prebuiltEmitter = prebuiltGo.AddComponent<PowerShieldEmitterBridge>();
    prebuiltEmitter.EnsureInitialized();
    prebuiltEmitter.EnsureBarrierChild();
    Assert.That(prebuiltEmitter.BarrierObject, Is.SameAs(existingChild));

    var localCustomData = new PowerShieldEmitterData();
    localCustomData.ConfigureForType(PowerShieldType.Custom);
    localCustomData.CurrentState = PowerShieldState.Active;
    prebuiltEmitter.SetData(localCustomData);
    localCustomData.SetConfiguredRadius(22f);
    Assert.That(prebuiltEmitter.NeedsMeshRebuild(), Is.True);
    Assert.That(prebuiltEmitter.Interact(null!, hold: false, alt: false), Is.True);
    Assert.That(localCustomData.IsUserEnabled, Is.False);

    prebuiltEmitter.Data = null!;
    Assert.Multiple(() =>
    {
      Assert.That(prebuiltEmitter.NetworkId, Is.Empty);
      Assert.That(prebuiltEmitter.IsWorldPointInsideShield(Vector3.zero), Is.False);
      Assert.That(prebuiltEmitter.ShouldAllowAttackFromWorldPoint(Vector3.zero), Is.False);
      Assert.That(prebuiltEmitter.NeedsMeshRebuild(), Is.False);
      Assert.That(prebuiltEmitter.GetHoverName(), Is.Not.Empty);
      Assert.That(prebuiltEmitter.GetHoverText(), Is.Not.Empty);
    });
  }

  private static GameObject? _mockVanillaShieldPrefab;
  private static bool GetMockVanillaPrefab(string name, ref GameObject? __result)
  {
    __result = name == "piece_shieldgenerator" ? _mockVanillaShieldPrefab : null;
    return false;
  }

  private static Collider? _singleWallCollider;
  private static bool SingleWallOverlapSphere(ref Collider[] __result)
  {
    __result = _singleWallCollider != null ? new[] { _singleWallCollider } : Array.Empty<Collider>();
    return false;
  }

  [Test]
  public void ClientSyncActiveInstances_ShieldRpcPeersAndUiPanelSave_CoverAllBranches()
  {
    // Populate all 6 bridge instance lists to cover Client_SyncActiveInstances completely
    var storageGo = new GameObject("StorageBridge"); storageGo.SetActive(false);
    var storageBridge = storageGo.AddComponent<PowerStorageBridge>();
    var conduitGo = new GameObject("ConduitBridge"); conduitGo.SetActive(false);
    var conduitBridge = conduitGo.AddComponent<PowerConduitPlateBridge>();
    var sourceGo = new GameObject("SourceBridge"); sourceGo.SetActive(false);
    var sourceBridge = sourceGo.AddComponent<PowerSourceBridge>();
    var consumerGo = new GameObject("ConsumerBridge"); consumerGo.SetActive(false);
    var consumerBridge = consumerGo.AddComponent<PowerConsumerBridge>();

    PowerStorageBridge.Instances.Add(storageBridge);
    PowerConduitPlateBridge.Instances.Add(conduitBridge);
    PowerSourceBridge.Instances.Add(sourceBridge);
    PowerConsumerBridge.Instances.Add(consumerBridge);
    try
    {
      Assert.DoesNotThrow(PowerNetworkControllerIntegration.Client_SyncActiveInstances);
    }
    finally
    {
      PowerStorageBridge.Instances.Remove(storageBridge);
      PowerConduitPlateBridge.Instances.Remove(conduitBridge);
      PowerSourceBridge.Instances.Remove(sourceBridge);
      PowerConsumerBridge.Instances.Remove(consumerBridge);
    }

    // Populate a ready peer + active network to cover Broadcast_ShieldHitVisual peer loop & NotifyNearbyNetworkPlayers
    var genZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Generator, Vector3.zero);
    var emitterZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Custom, new Vector3(2f, 0f, 0f));
    PowerSystemClusterManager.RegisterPowerData(genZdo);
    PowerSystemClusterManager.RegisterPowerData(emitterZdo);
    PowerSystemClusterManager.RebuildClusters(canWriteNetworkIds: true);

    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = 777L;
    peer.m_refPos = Vector3.zero;
    _harmony.Patch(
      AccessTools.Method(typeof(ZNetPeer), nameof(ZNetPeer.IsReady)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnTrue)));

    var znetPeers = (List<ZNetPeer>?)typeof(ZNet)
      .GetField("m_peers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.GetValue(ZNet.instance);
    znetPeers?.Add(peer);

    var emitterGo = new GameObject("UiEmitter");
    var emitterBridge = emitterGo.AddComponent<PowerShieldEmitterBridge>();
    emitterBridge.EnsureInitialized();
    PowerSystemRegistry.TryGetData<PowerShieldEmitterData>(emitterZdo, out var emitterData);
    emitterData!.StepSimulation(1f, 500f, 20f, 1, 0, 250f, out _);
    emitterBridge.SetData(emitterData);
    PowerShieldEmitterBridge.Instances.Add(emitterBridge);

    // Non-owner ZDO triggers SetOwner on server remote toggle
    emitterZdo.SetOwner(999L);
    var remoteCount = PowerShieldRPC.ApplyRemoteToggleOnServer(Vector3.zero, 50f, string.Empty, false);
    Assert.That(remoteCount, Is.EqualTo(1));

    // Broadcast hit visual to peer + client bridge
    _routedInvocations = 0;
    PowerShieldRPC.Broadcast_ShieldHitVisual(emitterZdo.m_uid, Vector3.zero, 0.5f, false);
    Assert.That(_routedInvocations, Is.GreaterThanOrEqualTo(1));

    // Exercise PowerSettingsUIPanel.RequestRebuildCustomHullForActiveZdo & OnSaveClicked with shield emitter
    var uiGo = new GameObject("PanelSaveTest");
    var panel = uiGo.AddComponent<PowerSettingsUIPanel>();
    typeof(PowerSettingsUIPanel).GetField("_activeZdo", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(panel, emitterZdo);
    panel.LoadShieldDraftFromZdo(emitterZdo);
    panel.ToggleDraftShieldEnabled();
    panel.AdjustDraftShieldRadius(2f);
    panel.RequestRebuildCustomHullForActiveZdo();
    typeof(PowerSettingsUIPanel).GetMethod("OnSaveClicked", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(panel, null);

    Assert.That(emitterData.IsUserEnabled, Is.EqualTo(panel.DraftShieldEnabled));

    // Trigger config SettingChanged events to cover PowerSystemConfig shield callbacks
    PowerSystemConfig.Shield_OverloadCooldownSeconds.Value = 240f;
    PowerSystemConfig.Shield_GeneratorTransferRatePerSecond.Value = 22f;
    PowerSystemConfig.Shield_EnergyPerHealthPoint.Value = 0.2f;
    PowerSystemConfig.Shield_BaseHealth.Value = 600f;
    PowerSystemConfig.Shield_HealthPerGeneratorBonus.Value = 300f;
    PowerSystemConfig.Shield_DomeMinRadius.Value = 5f;
    PowerSystemConfig.Shield_DomeBaseMaxRadius.Value = 14f;
    PowerSystemConfig.Shield_DomeRadiusBonusPerGenerator.Value = 7f;
    PowerSystemConfig.Shield_DomeRadiusBonusPerNearbyEmitter.Value = 4f;
    PowerSystemConfig.Shield_DomeHardMaxRadius.Value = 65f;
    PowerSystemConfig.Shield_DomeUpkeepPerMeter.Value = 0.25f;
    PowerSystemConfig.Shield_RectangleUpkeepPerSquareMeter.Value = 0.06f;
    PowerSystemConfig.Shield_CustomUpkeepPerSquareMeter.Value = 0.04f;
    PowerSystemConfig.Shield_DefaultAttackMode.Value = PowerShieldAttackMode.AllowInteriorAttacks;
    Assert.That(PowerShieldEmitterData.OverloadCooldownSecondsDefault, Is.EqualTo(240f));
    Assert.That(PowerShieldGeneratorData.TransferRatePerSecondDefault, Is.EqualTo(22f));
  }

  [Test]
  public void ShieldRemotePatches_CoversStartAttackInputBlockingPrimaryAndSecondaryActivation()
  {
    var playerGo = new GameObject("RemotePlayer");
    var player = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
    _unity.Registry.RegisterComponent(playerGo, player);
    PlayerLocalField?.SetValue(null, player);

    var remoteItem = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = PowerLocalization.Key_ShieldRemoteName }
    };
    var otherItem = new ItemDrop.ItemData
    {
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_hammer" }
    };

    _mockRightItem = remoteItem;
    _mockTakeInput = true;
    _mockHoverObj = null;
    _lastPlayerMessage = string.Empty;
    _mockButtonDown = string.Empty;

    _harmony.Patch(AccessTools.Method(typeof(Humanoid), "GetRightItem"),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockRightItem)));
    _harmony.Patch(AccessTools.Method(typeof(Player), "TakeInput"),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockTakeInput)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsDead)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InPlaceMode)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.InCutscene)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.IsTeleporting)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.GetHoverObject)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockHoverObj)));
    var msgMethod = AccessTools.Method(typeof(Player), nameof(Player.Message))
      ?? AccessTools.Method(typeof(Character), nameof(Character.Message));
    if (msgMethod != null)
    {
      _harmony.Patch(msgMethod,
        prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(CapturePlayerMessage)));
    }
    _harmony.Patch(AccessTools.Method(typeof(Menu), nameof(Menu.IsVisible)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockMenuVisible)));
    _harmony.Patch(AccessTools.Method(typeof(InventoryGui), nameof(InventoryGui.IsVisible)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Console), nameof(Console.IsVisible)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(TextInput), nameof(TextInput.IsVisible)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(StoreGui), nameof(StoreGui.IsVisible)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(Minimap), nameof(Minimap.IsOpen)),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    _harmony.Patch(AccessTools.Method(typeof(ZInput), nameof(ZInput.GetButtonDown), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(GetMockButtonDown)));
    var inputType = AccessTools.TypeByName("UnityEngine.Input");
    if (inputType != null)
    {
      _harmony.Patch(AccessTools.Method(inputType, "GetMouseButtonDown", new[] { typeof(int) }),
        prefix: new HarmonyMethod(typeof(PowerShieldBridgesRpcAndRemoteTests), nameof(ReturnFalse)));
    }

    // StartAttack_Prefix suppresses vanilla swing for Shield Remote and allows normal tools
    Assert.That(PowerShieldRemotePatches.StartAttack_Prefix(null!, null!, false), Is.True);
    Assert.That(PowerShieldRemotePatches.StartAttack_Prefix(player, null!, false), Is.False);
    _mockRightItem = otherItem;
    Assert.That(PowerShieldRemotePatches.StartAttack_Prefix(player, null!, false), Is.True);
    _mockRightItem = remoteItem;

    // ShouldBlockRemoteInput guards (null, TakeInput=false, blocking UI open)
    Assert.That(PowerShieldRemotePatches.ShouldBlockRemoteInput(null), Is.True);
    Assert.That(PowerShieldRemotePatches.ShouldBlockRemoteInput(player), Is.False);
    _mockTakeInput = false;
    Assert.That(PowerShieldRemotePatches.ShouldBlockRemoteInput(player), Is.True);
    _mockTakeInput = true;
    _mockMenuVisible = true;
    Assert.That(PowerShieldRemotePatches.ShouldBlockRemoteInput(player), Is.True);
    _mockMenuVisible = false;

    // PlayerUpdate_Postfix rising edge primary & secondary
    var activatedPrimary = 0;
    var activatedSecondary = 0;
    PowerShieldRemotePatches.OnShieldRemoteActivated = (_, _, secondary) =>
    {
      if (secondary) activatedSecondary++;
      else activatedPrimary++;
    };

    _mockButtonDown = "Attack";
    PowerShieldRemotePatches.PlayerUpdate_Postfix(player);
    _mockButtonDown = "SecondaryAttack";
    PowerShieldRemotePatches.PlayerUpdate_Postfix(player);
    Assert.That(activatedPrimary, Is.EqualTo(1));
    Assert.That(activatedSecondary, Is.EqualTo(1));

    // Default HandleRemoteActivation (primary toggle + secondary bind channel)
    PowerShieldRemotePatches.OnShieldRemoteActivated = null;
    PowerShieldRemotePatches.HandleRemoteActivation(player, remoteItem, isSecondary: false);
    Assert.That(_lastPlayerMessage, Is.Not.Empty);

    PowerShieldRemotePatches.HandleRemoteActivation(player, remoteItem, isSecondary: true);
    Assert.That(_lastPlayerMessage, Does.Contain("default"));

    // Secondary bind while aiming at a piece with a ZNetView on a custom channel
    var aimGo = new GameObject("AimedEmitter");
    var aimZdo = CreateZdo(PowerPrefabNames.Mechanism_Power_Shield_Emitter_Dome, Vector3.zero);
    aimZdo.Set(PowerZdoVars.PowerSystem_Channel, "fortress");
    var nv = (ZNetView)RuntimeHelpers.GetUninitializedObject(typeof(ZNetView));
    _unity.Registry.RegisterComponent(aimGo, nv);
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(nv, aimZdo);
    _mockHoverObj = aimGo;
    PowerShieldRemotePatches.HandleRemoteActivation(player, remoteItem, isSecondary: true);
    Assert.That(PowerShieldRemoteService.GetBoundChannel(remoteItem), Is.EqualTo("fortress"));
    _mockHoverObj = null;

    // Projectile_OnHit_Prefix guards (null / water / non-shield collider)
    var nonShieldCol = playerGo.AddComponent<BoxCollider>();
    Assert.That(PowerShieldRemotePatches.Projectile_OnHit_Prefix(null!, nonShieldCol, Vector3.zero, false), Is.True);
    var proj = (Projectile)RuntimeHelpers.GetUninitializedObject(typeof(Projectile));
    Assert.That(PowerShieldRemotePatches.Projectile_OnHit_Prefix(proj, nonShieldCol, Vector3.zero, true), Is.True);
    Assert.That(PowerShieldRemotePatches.Projectile_OnHit_Prefix(proj, nonShieldCol, Vector3.zero, false), Is.True);
  }

  private static ItemDrop.ItemData? _mockRightItem;
  private static bool _mockTakeInput = true;
  private static GameObject? _mockHoverObj;
  private static string _lastPlayerMessage = string.Empty;
  private static string _mockButtonDown = string.Empty;

  private static bool _mockMenuVisible;
  private static bool GetMockMenuVisible(ref bool __result) { __result = _mockMenuVisible; return false; }
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
  private static bool GetMockRightItem(ref ItemDrop.ItemData? __result) { __result = _mockRightItem; return false; }
  private static bool GetMockTakeInput(ref bool __result) { __result = _mockTakeInput; return false; }
  private static bool GetMockHoverObj(ref GameObject? __result) { __result = _mockHoverObj; return false; }
  private static bool CapturePlayerMessage(string msg) { _lastPlayerMessage = msg ?? string.Empty; return false; }
  private static bool GetMockButtonDown(string name, ref bool __result) { __result = string.Equals(name, _mockButtonDown, StringComparison.Ordinal); return false; }
}
