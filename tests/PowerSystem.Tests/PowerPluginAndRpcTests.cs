using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using NUnit.Framework;
using NUnity;
using PowerSystem;
using PowerSystem.Patches;
using PowerSystem.RPC;
using UnityEngine;
using PowerSystem.Integrations;
using PowerSystem.Components;
using PowerSystem.Services;
using PowerSystem.Compute;
using PowerSystem.Prefabs;
using PowerSystem.Interfaces;
using PowerSystem.SharedScripts;
using Zolantris.ModUtils.Power;

namespace PowerSystem.Tests;

[TestFixture]
[NonParallelizable]
public class PowerPluginAndRpcTests
{
  private UnityTestHarness _unity = null!;
  private Harmony _harmony = null!;

  private static object? _fakeZNet;
  private static object? _fakeRouted;
  private static object? _fakePlayer;
  private static bool _fakeIsServer = true;
  private static bool _fakeIsLocalServer = true;
  private static long _fakeServerPeerId = 1L;
  private static long _fakeLocalOwner = 10L;
  private static readonly List<ZNetPeer> FakePeers = new();
  private static int _invokedRoutedCalls;
  private static readonly Dictionary<string, Action<long, ZPackage>> RegisteredRouted = new();
  private static PrefabManager? _fakePrefabManager;
  private static PieceManager? _fakePieceManager;
  private static readonly List<string> AddedPieces = new();
  private static readonly List<(string PieceTable, string Category)> AddedPieceCategories = new();
  private static readonly Dictionary<string, CustomPiece> PiecesByName = new();

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZNet).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedInstanceField =
    typeof(ZRoutedRpc).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
    ?? typeof(ZRoutedRpc).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo PlayerLocalField =
    typeof(Player).GetField("m_localPlayer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedServerField =
    typeof(ZRoutedRpc).GetField("m_server", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZRoutedIdField =
    typeof(ZRoutedRpc).GetField("m_id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

  private object? _prevZNet;
  private object? _prevRouted;
  private object? _prevPlayer;

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.powerpluginrpc.{Guid.NewGuid():N}");

    _prevZNet = ZNetInstanceField.GetValue(null);
    _prevRouted = ZRoutedInstanceField.GetValue(null);
    _prevPlayer = PlayerLocalField.GetValue(null);

    _fakeIsServer = true;
    _fakeIsLocalServer = true;
    _fakeServerPeerId = 1L;
    _fakeLocalOwner = 10L;
    _invokedRoutedCalls = 0;
    FakePeers.Clear();
    RegisteredRouted.Clear();
    AddedPieces.Clear();
    AddedPieceCategories.Clear();
    PiecesByName.Clear();
    PowerRpcManager.ResetForTests();
    PowerRuntimeHost.Reset();
    PowerConsumerHookRegistry.Reset();
    PowerSystemPrefabs.ResetListenerForTests();

    _fakeZNet = RuntimeHelpers.GetUninitializedObject(typeof(ZNet));
    _fakeRouted = RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    _fakePlayer = RuntimeHelpers.GetUninitializedObject(typeof(Player));
    var playerGo = new GameObject("LocalPlayer");
    _unity.Registry.RegisterComponent(playerGo, (Component)_fakePlayer);

    ZNetInstanceField.SetValue(null, _fakeZNet);
    ZRoutedInstanceField.SetValue(null, _fakeRouted);
    PlayerLocalField.SetValue(null, _fakePlayer);
    ZRoutedServerField.SetValue(_fakeRouted, _fakeIsLocalServer);
    ZRoutedIdField.SetValue(_fakeRouted, _fakeServerPeerId);

    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.IsServer)), nameof(GetIsServer));
    PatchPrefix(AccessTools.Method(typeof(ZNet), nameof(ZNet.GetPeers)), nameof(GetPeers));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), "GetServerPeerID"), nameof(GetServerPeerId));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), "GetPeer"), nameof(GetPeer));
    PatchPrefix(AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.InvokeRoutedRPC), new[] { typeof(long), typeof(string), typeof(object[]) }), nameof(InvokeRouted));
    var regMethod = AccessTools.Method(typeof(ZRoutedRpc), nameof(ZRoutedRpc.Register), new[] { typeof(string), typeof(Action<long, ZPackage>) });
    if (regMethod != null && !regMethod.IsGenericMethodDefinition)
    {
      PatchPrefix(regMethod, nameof(RegisterRouted));
    }
    PatchPrefix(AccessTools.Method(typeof(Character), nameof(Character.GetOwner)), nameof(GetLocalOwner));
    PatchPrefix(AccessTools.Method(typeof(ZDO), nameof(ZDO.GetPosition)), nameof(GetZeroPos));
    PatchPrefix(AccessTools.Method(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) }), nameof(StartCoroutineImmediate));
    PatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(Skip));

    PatchPrefix(typeof(PrefabManager).TypeInitializer, nameof(Skip));
    PatchPrefix(typeof(PieceManager).TypeInitializer, nameof(Skip));
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
      {
        PatchPrefix(ctor, nameof(Skip));
      }
    }
    PatchAllOverloads(typeof(CustomPiece), "ApplyPieceConfig", nameof(Skip));
    PatchAllOverloads(typeof(PieceConfig), "Apply", nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), nameof(Skip));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)), nameof(GetPrefabManager));
    PatchPrefix(AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }), nameof(CreateClonedPrefab));
    PatchPrefix(AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)), nameof(GetPieceManager));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }), nameof(GetPiece));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPiece), new[] { typeof(CustomPiece) }), nameof(AddPiece));
    PatchPrefix(AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPieceCategory), new[] { typeof(string), typeof(string) }), nameof(AddPieceCategory));
  }

  [TearDown]
  public void TearDown()
  {
    PowerRpcManager.ResetForTests();
    PowerRuntimeHost.Reset();
    PowerConsumerHookRegistry.Reset();
    PowerSystemPrefabs.ResetListenerForTests();
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZRoutedInstanceField.SetValue(null, _prevRouted);
    PlayerLocalField.SetValue(null, _prevPlayer);
    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    if (target == null) return;
    _harmony.Patch(target, prefix: new HarmonyMethod(typeof(PowerPluginAndRpcTests), prefixName));
  }

  private void PatchAllOverloads(Type type, string name, string prefixName)
  {
    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
      if (m.Name == name) PatchPrefix(m, prefixName);
    }
  }

  private static bool _throwOnMigrate;
  private static bool MigratePrefix(ref int __result)
  {
    if (_throwOnMigrate) throw new InvalidOperationException("Simulated migration failure");
    __result = 0;
    return false;
  }

  private static bool Skip() => false;
  private static bool ReturnNull(ref object? __result) { __result = null; return false; }
  private static bool ReturnZeroInt(ref int __result) { __result = 0; return false; }
  private static bool GetIsServer(ref bool __result) { __result = _fakeIsServer; return false; }
  private static bool GetPeers(ref List<ZNetPeer> __result) { __result = FakePeers; return false; }
  private static bool GetServerPeerId(ref long __result) { __result = _fakeServerPeerId; return false; }
  private static bool GetPeer(ref ZNetPeer? __result) { __result = FakePeers.Count > 0 ? FakePeers[0] : null; return false; }
  private static bool InvokeRouted() { _invokedRoutedCalls++; return false; }
  private static bool RegisterRouted(string __0, Action<long, ZPackage> __1) { RegisteredRouted[__0] = __1; return false; }
  private static bool GetLocalOwner(ref long __result) { __result = _fakeLocalOwner; return false; }
  private static bool GetZeroPos(ref Vector3 __result) { __result = Vector3.zero; return false; }
  private static bool StartCoroutineImmediate(IEnumerator __0, ref Coroutine? __result)
  {
    var steps = 0;
    while (steps++ < 10 && __0.MoveNext()) { }
    __result = null;
    return false;
  }
  private static bool GetPrefabManager(ref PrefabManager? __result) { __result = _fakePrefabManager; return false; }
  private static bool GetPieceManager(ref PieceManager? __result) { __result = _fakePieceManager; return false; }
  private static bool CreateClonedPrefab(string __0, ref GameObject __result)
  {
    var go = new GameObject(__0);
    go.SetActive(false);
    __result = go;
    return false;
  }
  private static bool GetPiece(string __0, ref CustomPiece? __result) { PiecesByName.TryGetValue(__0, out __result); return false; }
  private static bool AddPiece(CustomPiece __0)
  {
    if (__0 != null && __0.PiecePrefab != null) AddedPieces.Add(__0.PiecePrefab.name);
    return false;
  }
  private static bool AddPieceCategory(string __0, string __1)
  {
    AddedPieceCategories.Add((__0, __1));
    return false;
  }

  [Test]
  public void PowerRuntimeHost_ReplaysQueuedPrefabCallbacks_And_ResetsAll()
  {
    var calls = 0;
    Action cb = () => calls++;

    PowerRuntimeHost.RegisterPrefabCallback(null!);
    PowerRuntimeHost.RegisterPrefabCallback(cb);
    PowerRuntimeHost.RegisterPrefabCallback(cb); // deduplicated
    Assert.That(PowerRuntimeHost.HasPrefabCallbackRegistrar, Is.False);
    Assert.That(calls, Is.EqualTo(0));

    PowerRuntimeHost.RegisterPrefabCallbackHandler = a => a();
    Assert.That(PowerRuntimeHost.HasPrefabCallbackRegistrar, Is.True);
    Assert.That(calls, Is.EqualTo(1));

    PowerRuntimeHost.RegisterPrefabCallback(() => calls += 5);
    Assert.That(calls, Is.EqualTo(6));

    PowerRuntimeHost.BeamMaterialProvider = () => null;
    PowerRuntimeHost.WireMaterialProvider = () => null;
    PowerRuntimeHost.ShouldBlockGameInputProvider = () => true;
    PowerRuntimeHost.Reset();
    Assert.Multiple(() =>
    {
      Assert.That(PowerRuntimeHost.HasPrefabCallbackRegistrar, Is.False);
      Assert.That(PowerRuntimeHost.BeamMaterialProvider, Is.Null);
      Assert.That(PowerRuntimeHost.WireMaterialProvider, Is.Null);
      Assert.That(PowerRuntimeHost.ShouldBlockGameInputProvider, Is.Null);
    });
  }

  [Test]
  public void PowerRpcManager_And_Entity_CoverRegisterSendNearbyAndPatches()
  {
    var calls = 0;
    PowerRpcCoroutine handler = (_, _) =>
    {
      calls++;
      return Empty();
    };

    PowerRpcManager.RegisterModuleRegistrar(null!);
    Action registrar = () =>
    {
      var e = PowerRpcManager.RegisterRPC("Ping", handler);
      Assert.That(PowerRpcManager.RegisterRPC("Ping", handler), Is.SameAs(e));
    };
    PowerRpcManager.RegisterModuleRegistrar(registrar);
    PowerRpcManager.RegisterModuleRegistrar(registrar);

    // Null ZRoutedRpc defers registration
    ZRoutedInstanceField.SetValue(null, null);
    PowerRpcManager.RegisterAllRPCs();
    Assert.That(PowerRpcManager.HasRegistered, Is.False);

    // Valid ZRoutedRpc registers cleanly via generic Register<ZPackage> or postfix hooks
    ZRoutedInstanceField.SetValue(null, _fakeRouted);
    var entity = PowerRpcManager.RegisterRPC("Pong", handler);
    Assert.That(entity.Name, Does.Contain("PowerSystem_Pong"));

    var pkg = new ZPackage();
    // Send when ZNet is null logs warning and returns
    ZNetInstanceField.SetValue(null, null);
    entity.Send(pkg);
    Assert.That(calls, Is.EqualTo(0));

    // Send to everyone executes locally & invokes routed
    ZNetInstanceField.SetValue(null, _fakeZNet);
    entity.Send(pkg, canRunOnClient: true);
    Assert.That(calls, Is.EqualTo(1));
    Assert.That(_invokedRoutedCalls, Is.EqualTo(1));

    // Self-call on local server executes locally without invoking routed
    entity.Send(_fakeServerPeerId, pkg, canRunOnClient: true);
    Assert.That(calls, Is.EqualTo(2));
    Assert.That(_invokedRoutedCalls, Is.EqualTo(1));

    // SendNearby on non-server warns & returns
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    _fakeIsServer = false;
    entity.SendNearby(pkg, zdo, 50f);
    PowerRpcManager.RunIfNearby(zdo, 50f, _ => { });

    // SendNearby on server with nearby peer + player
    _fakeIsServer = true;
    var peer = (ZNetPeer)RuntimeHelpers.GetUninitializedObject(typeof(ZNetPeer));
    peer.m_uid = 99L;
    peer.m_refPos = Vector3.zero;
    FakePeers.Add(peer);
    entity.SendNearby(pkg, zdo, 50f, canRunOnClient: true);
    Assert.That(_invokedRoutedCalls, Is.GreaterThanOrEqualTo(2));

    // Nearby helpers
    Assert.That(PowerRpcManager.HasNearbyPlayersOrPeers(new List<ZDO> { null!, zdo }, 50f), Is.True);
    PlayerLocalField.SetValue(null, null);
    Assert.That(PowerRpcManager.HasNearbyPlayersOrPeers(new List<ZDO> { zdo }, 50f), Is.True);
    ZNetInstanceField.SetValue(null, null);
    Assert.That(PowerRpcManager.HasNearbyPlayersOrPeers(new List<ZDO> { zdo }, 50f), Is.False);
    Assert.That(PowerRpcManager.TryGetNearbyPeers(null, 50f, out _), Is.False);

    // Clear on ZRoutedRpc instance change
    ZNetInstanceField.SetValue(null, _fakeZNet);
    var secondRouted = (ZRoutedRpc)RuntimeHelpers.GetUninitializedObject(typeof(ZRoutedRpc));
    var funcsField = typeof(ZRoutedRpc).GetField("m_functions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    if (funcsField != null)
    {
      funcsField.SetValue(secondRouted, Activator.CreateInstance(funcsField.FieldType));
    }
    ZRoutedInstanceField.SetValue(null, secondRouted);
    // Direct coverage for PowerRpcManagerPatches entrypoints
    PowerRpcManagerPatches.ZNet_Start_Postfix();
    PowerRpcManagerPatches.Game_Start_Postfix();

    // Direct coverage for PowerSystemPlugin lifecycle (OnDestroy, quitting guard, constants)
    Assert.That(PowerSystemPlugin.ModGuid, Is.EqualTo("zolantris.PowerSystem"));
    Assert.That(PowerSystemPlugin.Version, Is.EqualTo("7.0.0"));
    var pluginGo = new GameObject("PowerSystemPluginGo");
    pluginGo.SetActive(false);
    var plugin = (PowerSystemPlugin)RuntimeHelpers.GetUninitializedObject(typeof(PowerSystemPlugin));
    _unity.Registry.RegisterComponent(pluginGo, plugin);
    var onDestroy = typeof(PowerSystemPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuit = typeof(PowerSystemPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
    var quittingField = typeof(PowerSystemPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
    var prevQuitting = (bool)quittingField.GetValue(null)!;
    try
    {
      quittingField.SetValue(null, false);
      onDestroy.Invoke(plugin, null);

      // Cover ModConfigSync lazy getter without triggering ServerSync.VersionCheck..cctor
      var syncField = typeof(PowerSystemPlugin).GetField("_modConfigSync", BindingFlags.Static | BindingFlags.NonPublic)!;
      var prevSync = syncField.GetValue(null);
      var prevOverride = Zolantris.ModUtils.HarmonyHelper.PatchAllOverride;
      var cfgPath = Path.Combine(Path.GetTempPath(), $"ps_awake_{Guid.NewGuid():N}.cfg");
      var cfg = new ConfigFile(cfgPath, false) { SaveOnConfigSet = false };
      try
      {
        var csType = typeof(ServerSync.ConfigSync);
        var vcType = csType.Assembly.GetType("ServerSync.VersionCheck");
        if (vcType?.TypeInitializer != null) PatchPrefix(vcType.TypeInitializer, nameof(Skip));
        if (csType.TypeInitializer != null) PatchPrefix(csType.TypeInitializer, nameof(Skip));
        PatchPrefix(AccessTools.Constructor(csType, new[] { typeof(string) }), nameof(Skip));
        PatchPrefix(AccessTools.PropertySetter(csType, nameof(ServerSync.ConfigSync.IsLocked)), nameof(Skip));
        syncField.SetValue(null, null);
        Assert.That(PowerSystemPlugin.ModConfigSync, Is.Not.Null);
        Assert.That(PowerSystemPlugin.ModConfigSync, Is.SameAs(syncField.GetValue(null)));

        // Cover Awake() cleanly (normal path + LegacyConfigMigrator catch path)
        Zolantris.ModUtils.HarmonyHelper.PatchAllOverride = (_, _) => { };
        typeof(BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(plugin, cfg);
        PatchPrefix(AccessTools.PropertyGetter(typeof(BaseUnityPlugin), "Logger"), nameof(ReturnNull));
        PatchPrefix(AccessTools.Method(typeof(Zolantris.ModUtils.LoggerProvider), nameof(Zolantris.ModUtils.LoggerProvider.Setup), new[] { typeof(BepInEx.Logging.ManualLogSource), typeof(Assembly) }), nameof(Skip));
        PatchPrefix(AccessTools.Method(typeof(Zolantris.ModUtils.LegacyConfigMigrator), nameof(Zolantris.ModUtils.LegacyConfigMigrator.MigrateFromValheimRaft)), nameof(MigratePrefix));
        PatchPrefix(AccessTools.PropertyGetter(typeof(PowerSystemPlugin), nameof(PowerSystemPlugin.ModConfigSync)), nameof(ReturnNull));
        PatchPrefix(AccessTools.Method(typeof(PowerSystemClusterManager), nameof(PowerSystemClusterManager.Init)), nameof(Skip));
        PatchPrefix(AccessTools.Method(typeof(PowerNetworkController), nameof(PowerNetworkController.Awake)), nameof(Skip));
        _throwOnMigrate = false;
        typeof(PowerSystemPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null);
        Assert.That(PowerSystemPlugin.Instance, Is.SameAs(plugin));
        onDestroy.Invoke(plugin, null);
        Assert.That(PowerSystemPlugin.Instance, Is.Null);

        _throwOnMigrate = true;
        PatchPrefix(AccessTools.Method(typeof(PowerSystem.Config.PowerSystemConfig), nameof(PowerSystem.Config.PowerSystemConfig.OnBindConfig)), nameof(Skip));
        Assert.DoesNotThrow(() => typeof(PowerSystemPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(plugin, null));
        onDestroy.Invoke(plugin, null);
      }
      finally
      {
        _throwOnMigrate = false;
        Zolantris.ModUtils.HarmonyHelper.PatchAllOverride = prevOverride;
        syncField.SetValue(null, prevSync);
        if (File.Exists(cfgPath)) File.Delete(cfgPath);
      }

      onQuit.Invoke(null, null);
      onDestroy.Invoke(plugin, null);
    }
    finally
    {
      quittingField.SetValue(null, prevQuitting);
    }
  }

  [Test]
  public void PowerSystemHarnessSimulation_BindsStepsAndConsumes()
  {
    var srcGo = new GameObject("PowerSource_Plains");
    srcGo.SetActive(false);
    var src = srcGo.AddComponent<PowerSourceComponent>();
    src.Data.FuelCapacity = 100f;

    var stgGo = new GameObject("PowerStorage_Mountain");
    stgGo.SetActive(false);
    var stg = stgGo.AddComponent<PowerStorageComponent>();
    stg.Data.EnergyCapacity = 500f;

    _namedGameObjects["PowerSource_Plains"] = srcGo;
    _namedGameObjects["PowerStorage_Mountain"] = stgGo;
    PatchPrefix(AccessTools.Method(typeof(GameObject), nameof(GameObject.Find), new[] { typeof(string) }), nameof(FindNamedGameObject));

    var sim = new PowerSystemHarnessSimulation();
    Assert.That(sim.HasStorage, Is.False);
    Assert.That(sim.Consume(10f), Is.EqualTo(0f));

    sim.BindSceneObjects("scene_power", 25f, 1000f, 500f);
    Assert.That(sim.HasStorage, Is.True);
    Assert.That(sim.AvailableEnergy, Is.EqualTo(500f).Within(0.1f));

    var afterStep = sim.Step(1f, 25f, 1000f);
    Assert.That(afterStep, Is.GreaterThanOrEqualTo(500f));

    var consumed = sim.Consume(20f);
    Assert.That(consumed, Is.EqualTo(20f).Within(0.1f));
    Assert.That(sim.AvailableEnergy, Is.EqualTo(afterStep - 20f).Within(0.1f));
  }

  [Test]
  public void PowerSystemPrefabs_StandaloneFallbackAndHostedHost()
  {
    // Missing asset provider skips gracefully
    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.That(AddedPieces, Is.Empty);

    // Provide templates in standalone mode (no PreparePiecePrefabHandler / AddCustomPieceHandler)
    var template = new GameObject("Template");
    template.SetActive(false);
    PowerRuntimeHost.PrefabAssetProvider = _ => template;
    PowerRuntimeHost.SpriteAssetProvider = _ => null;
    PowerSystemPrefabs.ResetListenerForTests();
    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.That(AddedPieces.Count, Is.EqualTo(5));

    // Hosted mode with custom handlers & recipe toggle
    AddedPieces.Clear();
    AddedPieceCategories.Clear();
    var prepared = 0;
    var customAdded = 0;
    var hoisted = 0;
    Action<string, bool>? recipeCallback = null;
    PowerRuntimeHost.SubscribeRecipeChanged = cb => recipeCallback = cb;
    PowerRuntimeHost.UnsubscribeRecipeChanged = _ => recipeCallback = null;
    PowerRuntimeHost.HoistSnapPointsHandler = _ => hoisted++;
    PowerRuntimeHost.PreparePiecePrefabHandler = (_, _, _, _, _) => prepared++;
    PowerRuntimeHost.AddCustomPieceHandler = (_, _) => customAdded++;
    PowerRuntimeHost.PieceTableNameProvider = () => "CustomTable";
    PowerRuntimeHost.PowerCategoryNameProvider = () => "Power";
    PowerRuntimeHost.IsRecipeEnabledProvider = _ => false;
    PowerRuntimeHost.RecipeRequirementsProvider = _ => Array.Empty<RequirementConfig>();

    PowerSystemPrefabs.ResetListenerForTests();
    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.Multiple(() =>
    {
      Assert.That(prepared, Is.EqualTo(5));
      Assert.That(customAdded, Is.EqualTo(5));
      Assert.That(hoisted, Is.EqualTo(1));
      Assert.That(recipeCallback, Is.Not.Null);
      Assert.That(PowerSystemPrefabs.HasRegisteredPrefabs, Is.True);
    });

    // Idempotent second call via RegisterPrefabsIfNeeded / OnVanillaPrefabsAvailable
    PowerSystemPlugin.OnVanillaPrefabsAvailable();
    Assert.That(prepared, Is.EqualTo(5));

    var pieceGo = new GameObject(PowerPrefabNames.Mechanism_Power_Pylon);
    pieceGo.AddComponent<Piece>();
    var cp = new CustomPiece(pieceGo, false, new PieceConfig());
    PiecesByName[PowerPrefabNames.Mechanism_Power_Pylon] = cp;
    recipeCallback!(PowerPrefabNames.Mechanism_Power_Pylon, false);
    Assert.That(cp.Piece.m_enabled, Is.False);

    // Standalone bundle providers when bundle is absent vs registered
    PowerRuntimeHost.Reset();
    ValheimVehicles.Prefabs.AssetBundleRegistry.Reset();
    PowerSystemPlugin.EnsureStandaloneBundleAndProviders(typeof(PowerSystemPlugin).Assembly);

    var fakePowerBundle = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle));
    ValheimVehicles.Prefabs.AssetBundleRegistry.RegisterBundle("power-system", fakePowerBundle);
    var loadAsset = AccessTools.Method(typeof(AssetBundle), "LoadAsset", new[] { typeof(string), typeof(Type) });
    _harmony.Patch(
      loadAsset,
      prefix: new HarmonyMethod(typeof(PowerPluginAndRpcTests), nameof(FakePowerLoadAsset)),
      transpiler: new HarmonyMethod(typeof(PowerPluginAndRpcTests), nameof(StripLoadAssetBody)));
    PatchPrefix(AccessTools.Constructor(typeof(Material), new[] { typeof(Material) }), nameof(Skip));
    PatchPrefix(AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) }), nameof(Skip));
    PatchPrefix(AccessTools.PropertySetter(typeof(Material), nameof(Material.color)), nameof(Skip));
    try
    {
      PowerSystemPlugin.EnsureStandaloneBundleAndProviders(typeof(PowerSystemPlugin).Assembly);
      Assert.Multiple(() =>
      {
        Assert.That(PowerRuntimeHost.PrefabAssetProvider!("Mechanism_Power_Storage_Eitr"), Is.Not.Null);
        Assert.That(PowerRuntimeHost.PrefabAssetProvider!("Mechanism_Power_Source_Eitr"), Is.Not.Null);
        Assert.That(PowerRuntimeHost.PrefabAssetProvider!("Mechanism_Power_Activator_Plate"), Is.Not.Null);
        Assert.That(PowerRuntimeHost.PrefabAssetProvider!("Mechanism_PowerPylon"), Is.Not.Null);
        Assert.That(PowerRuntimeHost.PrefabAssetProvider!("Unknown"), Is.Null);
        Assert.That(PowerRuntimeHost.BeamMaterialProvider!(), Is.Not.Null);
        Assert.That(PowerRuntimeHost.WireMaterialProvider!(), Is.Not.Null);
      });
      _returnNullBeamMat = true;
      Assert.That(PowerRuntimeHost.BeamMaterialProvider!(), Is.Not.Null);
      _returnNullBeamMat = false;
    }
    finally
    {
      _returnNullBeamMat = false;
      ValheimVehicles.Prefabs.AssetBundleRegistry.Reset();
    }
  }

  [Test]
  public void PowerHoverComponent_RemoveItemsByName_HandlesNullAndRemoval()
  {
    Assert.That(PowerHoverComponent.RemoveItemsByName(null, "$item_eitr", 5), Is.EqualTo(0));
    var inv = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory));
    Assert.That(PowerHoverComponent.RemoveItemsByName(inv, "$item_eitr", 0), Is.EqualTo(0));

    var item = new ItemDrop.ItemData { m_stack = 3 };
    var getCalls = 0;
    PatchPrefix(AccessTools.Method(typeof(Inventory), nameof(Inventory.GetItem), new[] { typeof(string), typeof(int), typeof(bool) }), nameof(Skip));
    _harmony.Unpatch(AccessTools.Method(typeof(Inventory), nameof(Inventory.GetItem), new[] { typeof(string), typeof(int), typeof(bool) }), HarmonyPatchType.Prefix, _harmony.Id);
    _itemToReturn = item;
    _getItemCallback = () => ++getCalls == 1 ? item : null;
    PatchPrefix(AccessTools.Method(typeof(Inventory), nameof(Inventory.GetItem), new[] { typeof(string), typeof(int), typeof(bool) }), nameof(FakeGetItem));
    PatchPrefix(AccessTools.Method(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(ItemDrop.ItemData), typeof(int) }), nameof(FakeRemoveItem));

    Assert.That(PowerHoverComponent.RemoveItemsByName(inv, "$item_eitr", 5), Is.EqualTo(3));
    _itemToReturn = null;
    _getItemCallback = null;
  }

  private static ItemDrop.ItemData? _itemToReturn;
  private static Func<ItemDrop.ItemData?>? _getItemCallback;
  private static bool FakeGetItem(ref ItemDrop.ItemData? __result)
  {
    __result = _getItemCallback != null ? _getItemCallback() : _itemToReturn;
    return false;
  }
  private static bool FakeRemoveItem(ItemDrop.ItemData __0, int __1, ref bool __result)
  {
    __0.m_stack -= __1;
    __result = true;
    return false;
  }

  private static readonly Dictionary<string, GameObject> _namedGameObjects = new();
  private static bool FindNamedGameObject(string __0, ref GameObject? __result)
  {
    _namedGameObjects.TryGetValue(__0, out __result);
    return false;
  }

  private static bool _returnNullBeamMat;
  private static IEnumerable<CodeInstruction> StripLoadAssetBody(IEnumerable<CodeInstruction> _, MethodBase __)
  {
    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldnull);
    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
  }
  private static bool FakePowerLoadAsset(string __0, Type __1, ref UnityEngine.Object? __result)
  {
    if (_returnNullBeamMat && string.Equals(__0, "M_EitrTransferBeam.mat", StringComparison.OrdinalIgnoreCase))
    {
      __result = null;
      return false;
    }

    __result = __1 == typeof(GameObject)
      ? new GameObject(__0)
      : (UnityEngine.Object)RuntimeHelpers.GetUninitializedObject(__1);
    return false;
  }

  private static IEnumerator Empty()
  {
    yield break;
  }

  [Test]
  public void OnVanillaPrefabsAvailable_DefersToExternalHostAndSubscribesRecipeListenerWhenAvailable()
  {
    var template = new GameObject("PowerTemplate");
    PowerRuntimeHost.PrefabAssetProvider = _ => template;
    PowerRuntimeHost.DeferStandalonePrefabRegistration = true;

    // Must NOT register standalone into vanilla Hammer/Misc while VehicleCore is present.
    PowerSystemPlugin.OnVanillaPrefabsAvailable();
    Assert.Multiple(() =>
    {
      Assert.That(PowerSystemPrefabs.HasRegisteredPrefabs, Is.False);
      Assert.That(AddedPieces, Is.Empty);
    });

    // Also defers when a prefab callback registrar is already installed.
    PowerRuntimeHost.DeferStandalonePrefabRegistration = false;
    PowerRuntimeHost.SetPrefabCallbackRegistrar(_ => { });
    PowerSystemPlugin.OnVanillaPrefabsAvailable();
    Assert.Multiple(() =>
    {
      Assert.That(PowerSystemPrefabs.HasRegisteredPrefabs, Is.False);
      Assert.That(AddedPieces, Is.Empty);
    });

    // Calling RegisterPrefabs without SubscribeRecipeChanged must not block later subscription.
    PowerRuntimeHost.Reset();
    PowerRuntimeHost.PrefabAssetProvider = _ => template;
    PowerSystemPrefabs.ResetListenerForTests();
    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.Multiple(() =>
    {
      Assert.That(PowerSystemPrefabs.HasRegisteredPrefabs, Is.True);
      Assert.That(AddedPieceCategories, Does.Contain(("Hammer", "Power")));
    });

    Action<string, bool>? recipeCallback = null;
    PowerRuntimeHost.SubscribeRecipeChanged = cb => recipeCallback = cb;
    PowerSystemPrefabs.Instance.RegisterPrefabs();
    Assert.That(recipeCallback, Is.Not.Null);
  }
}
