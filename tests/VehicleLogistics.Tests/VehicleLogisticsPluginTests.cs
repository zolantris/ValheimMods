using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using ServerSync;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.Prefabs;
using ValheimVehicles.Prefabs.Registry;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using ValheimVehicles.UI;
using VehicleLogistics;
using VehicleLogistics.Patches;
using VehicleLogistics.Services;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleLogistics.Tests;

[TestFixture]
[NonParallelizable]
public class VehicleLogisticsPluginTests
{
  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private string _tempConfigPath = string.Empty;
  private static ConfigSync? _fakeConfigSync;
  private static PieceManager? _fakePieceManager;
  private static PrefabManager? _fakePrefabManager;
  private static RenderManager? _fakeRenderManager;
  private static readonly Dictionary<string, CustomPiece> PiecesByName = new();
  private static readonly List<string> AddedPieceNames = new();

  private static bool Skip() => false;
  private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
  private static bool ReturnNullObject(ref object? __result) { __result = null; return false; }
  private static bool ReturnZeroSprite(ref Sprite? __result) { __result = null; return false; }
  private static bool ReturnDummyGameObject(string __0, ref GameObject __result)
  {
    __result = new GameObject(__0);
    return false;
  }
  private static bool ReturnClonedGameObject(string __0, ref GameObject __result)
  {
    __result = new GameObject(__0);
    return false;
  }
  private static bool ReturnFakeCube(PrimitiveType __0, ref GameObject __result)
  {
    __result = new GameObject($"Cube_{__0}");
    return false;
  }
  private static bool ReturnEmptyPieceTableName(ref string __result) { __result = "Hammer"; return false; }
  private static bool ReturnSameString(string __0, ref string __result) { __result = __0; return false; }
  private static bool ReturnEmptyReqs(ref RequirementConfig[] __result) { __result = Array.Empty<RequirementConfig>(); return false; }
  private static bool CaptureAddPiece(CustomPiece __0, ref bool __result)
  {
    if (__0?.PiecePrefab != null) AddedPieceNames.Add(__0.PiecePrefab.name);
    __result = true;
    return false;
  }
  private static bool ReturnFakeNetView(ref ZNetView? __result)
  {
    __result = null;
    return false;
  }
  private static bool ReturnFakePiece(GameObject __1, ref Piece __result)
  {
    __result = __1.AddComponent<Piece>();
    return false;
  }
  private static bool ReturnFakeWnt(GameObject __0, ref WearNTear __result)
  {
    __result = __0.AddComponent<WearNTear>();
    return false;
  }
  private static bool GetFakeConfigSync(ref ConfigSync __result)
  {
    __result = _fakeConfigSync ??= ValheimMods.TestKit.ServerSyncTestHelper.CreateHeadlessConfigSync("VehicleLogistics");
    return false;
  }
  private static bool GetFakePieceManager(ref PieceManager? __result)
  {
    __result = _fakePieceManager;
    return false;
  }
  private static bool GetFakePrefabManager(ref PrefabManager? __result)
  {
    __result = _fakePrefabManager;
    return false;
  }
  private static bool GetFakeRenderManager(ref RenderManager? __result)
  {
    __result = _fakeRenderManager;
    return false;
  }
  private static bool FakeGetPiece(string pieceName, ref CustomPiece? __result)
  {
    PiecesByName.TryGetValue(pieceName, out __result);
    return false;
  }

  private static readonly Harmony StaticInitHarmony = new("test.vehiclelogistics.staticinits");
  private static bool _staticInitsPatched;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    if (_staticInitsPatched) return;
    _staticInitsPatched = true;

    var skip = new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip));
    if (AccessTools.Method(typeof(WearNTear), "Awake") != null)
      StaticInitHarmony.Patch(AccessTools.Method(typeof(WearNTear), "Awake"), prefix: skip);
    if (AccessTools.Method(typeof(Container), "Awake") != null)
      StaticInitHarmony.Patch(AccessTools.Method(typeof(Container), "Awake"), prefix: skip);
    if (AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)) != null)
      StaticInitHarmony.Patch(AccessTools.PropertySetter(typeof(CustomPiece), nameof(CustomPiece.Category)), prefix: skip);
    if (typeof(PieceManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PieceManager).TypeInitializer, prefix: skip);
    if (typeof(PrefabManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(PrefabManager).TypeInitializer, prefix: skip);
    if (typeof(RenderManager).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(RenderManager).TypeInitializer, prefix: skip);

    var vcType = typeof(ConfigSync).Assembly.GetType("ServerSync.VersionCheck");
    if (vcType?.TypeInitializer != null)
      StaticInitHarmony.Patch(vcType.TypeInitializer, prefix: skip);
    if (typeof(ConfigSync).TypeInitializer != null)
      StaticInitHarmony.Patch(typeof(ConfigSync).TypeInitializer, prefix: skip);
    var csCtor = typeof(ConfigSync).GetConstructor(new[] { typeof(string) });
    if (csCtor != null)
      StaticInitHarmony.Patch(csCtor, prefix: skip);
    var customEntityType = AccessTools.TypeByName("Jotunn.Entities.CustomEntity");
    if (customEntityType != null)
    {
      foreach (var ctor in customEntityType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        StaticInitHarmony.Patch(ctor, prefix: skip);
    }
  }

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.vehiclelogistics.{Guid.NewGuid():N}");
    PiecesByName.Clear();
    LogisticsBridgeRegistry.Reset();
    PowerServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    LogisticsPrefabs.ResetListenerForTests();
    HarmonyHelper.PatchAllOverride = null;
  }

  [TearDown]
  public void TearDown()
  {
    _harmony.UnpatchAll(_harmony.Id);
    HarmonyHelper.PatchAllOverride = null;
    PiecesByName.Clear();
    LogisticsBridgeRegistry.Reset();
    PowerServiceRegistry.Reset();
    AssetBundleRegistry.Reset();
    LogisticsPrefabs.ResetListenerForTests();
    _harness.Dispose();
    if (!string.IsNullOrEmpty(_tempConfigPath) && File.Exists(_tempConfigPath))
    {
      File.Delete(_tempConfigPath);
    }
  }

  [Test]
  public void AssemblyMetadata_AreConfiguredCorrectly()
  {
    var asm = typeof(VehicleLogisticsPlugin).Assembly;
    Assert.Multiple(() =>
    {
      Assert.That(asm.GetName().Name, Is.EqualTo("VehicleLogistics"));
      Assert.That(asm.GetName().Version, Is.EqualTo(new System.Version(7, 0, 0, 0)));
      Assert.That(VehicleLogisticsPlugin.ModGuid, Is.EqualTo("zolantris.VehicleLogistics"));
      Assert.That(VehicleLogisticsPlugin.ModName, Is.EqualTo("VehicleLogistics"));
      Assert.That(VehicleLogisticsPlugin.Version, Is.EqualTo("7.0.0"));
      Assert.That(VehicleLogisticsPlugin.RequiredVehicleCoreMajorVersion, Is.EqualTo(7));
    });
  }

  [Test]
  public void RegisterPowerParticipants_RegistersAllFourCratesAsPassiveConsumers()
  {
    var registered = new List<PowerClusterParticipantDescriptor>();
    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);
    mockService.When(s => s.RegisterClusterParticipant(Arg.Any<PowerClusterParticipantDescriptor>()))
      .Do(ci => registered.Add(ci.Arg<PowerClusterParticipantDescriptor>()));
    PowerServiceRegistry.Register(mockService);

    var count = VehicleLogisticsPlugin.RegisterPowerParticipants();

    Assert.That(count, Is.EqualTo(4));
    Assert.That(registered, Has.Count.EqualTo(4));
    foreach (var desc in registered)
    {
      Assert.That(desc.Role, Is.EqualTo(PowerClusterRole.PassiveConsumer));
    }
  }

  [Test]
  public void PluginAwakeAndOnDestroy_WiresAndUnwiresBridgeModuleAndPatches()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vl_plugin_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var patchedTypes = new List<Type>();
    HarmonyHelper.PatchAllOverride = (_, type) => patchedTypes.Add(type);

    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    var boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    var prevKeys = new List<string>(boundKeys);

    var go = new GameObject("VehicleLogisticsPluginHost");
    go.SetActive(false);
    var plugin = (VehicleLogisticsPlugin)RuntimeHelpers.GetUninitializedObject(typeof(VehicleLogisticsPlugin));
    _harness.Registry.RegisterComponent(go, plugin);
    var logger = BepInEx.Logging.Logger.CreateLogSource("VehicleLogistics.Test");

    typeof(BepInEx.BaseUnityPlugin).GetField("<Logger>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, logger);
    typeof(BepInEx.BaseUnityPlugin).GetField("<Config>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(plugin, cfg);

    var awake = typeof(VehicleLogisticsPlugin).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onDestroy = typeof(VehicleLogisticsPlugin).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var onQuitting = typeof(VehicleLogisticsPlugin).GetMethod("OnApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;
    var quittingFlag = typeof(VehicleLogisticsPlugin).GetField("_isApplicationQuitting", BindingFlags.Static | BindingFlags.NonPublic)!;

    try
    {
      boundKeys.Clear();
      Assert.That(VehicleLogisticsPlugin.ModConfigSync, Is.Not.Null);
      ValheimMods.TestKit.ServerSyncTestHelper.InitializeHeadlessFields(VehicleLogisticsPlugin.ModConfigSync, VehicleLogisticsPlugin.ModName);
      awake.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleLogisticsPlugin.Instance, Is.SameAs(plugin));
        Assert.That(LogisticsBridgeRegistry.Current, Is.SameAs(LogisticsBridgeService.Instance));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Has.Count.EqualTo(1));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules()[0].ModuleId, Is.EqualTo("VehicleLogistics"));
        Assert.That(patchedTypes, Does.Contain(typeof(Logistics_Patches)));
      });

      onDestroy.Invoke(plugin, null);

      Assert.Multiple(() =>
      {
        Assert.That(VehicleLogisticsPlugin.Instance, Is.Null);
        Assert.That(LogisticsBridgeRegistry.Current, Is.SameAs(NoOpLogisticsBridge.Instance));
        Assert.That(AssetBundleRegistry.GetOrderedPrefabModules(), Is.Empty);
      });

      // Exercise migration catch path cleanly
      _harmony.Patch(
        AccessTools.Method(typeof(LegacyConfigMigrator), nameof(LegacyConfigMigrator.MigrateFromValheimRaft)),
        prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ThrowMigrationError)));
      boundKeys.Clear();
      Assert.DoesNotThrow(() => awake.Invoke(plugin, null));

      // Exercise OnApplicationQuitting early-return guard
      onQuitting.Invoke(null, null);
      onDestroy.Invoke(plugin, null);
      Assert.That(VehicleLogisticsPlugin.Instance, Is.SameAs(plugin));
    }
    finally
    {
      quittingFlag.SetValue(null, false);
      boundKeys.Clear();
      foreach (var k in prevKeys) boundKeys.Add(k);
    }
  }

  private static bool ThrowMigrationError() => throw new IOException("Simulated migration failure");

  [Test]
  public void LogisticsPatches_ZNetHooks_InvokeManagerSafely()
  {
    var startMethod = typeof(Logistics_Patches).GetMethod("ZNet_Start_InitLogistics", BindingFlags.Static | BindingFlags.NonPublic)!;
    var saveMethod = typeof(Logistics_Patches).GetMethod("ZNet_SaveWorld_PersistLogistics", BindingFlags.Static | BindingFlags.NonPublic)!;

    _harmony.Patch(
      AccessTools.Method(typeof(LogisticsManager), nameof(LogisticsManager.EnsureInstance)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip)));

    Assert.DoesNotThrow(() => startMethod.Invoke(null, null));
    Assert.DoesNotThrow(() => saveMethod.Invoke(null, null));
  }

  [Test]
  public void LogisticsBridgeService_EvaluatesNearbyNetworkCountsAndTransferRequests()
  {
    var active = false;
    var snapshots = new Dictionary<string, LogisticsContainerSnapshot>
    {
      ["supply_1"] = new()
      {
        CrateId = "supply_1",
        Position = new Vector3(0f, 0f, 0f),
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Supply },
        Slots = new List<LogisticsSlotSnapshot>
        {
          new("Wood", 25, 50),
          new("Stone", 10, 50)
        }
      },
      ["buffer_1"] = new()
      {
        CrateId = "buffer_1",
        Position = new Vector3(5f, 0f, 0f),
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Buffer },
        Slots = new List<LogisticsSlotSnapshot>
        {
          new("wood", 15, 50)
        }
      },
      ["demand_far"] = new()
      {
        CrateId = "demand_far",
        Position = new Vector3(100f, 0f, 0f),
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Demand },
        Slots = new List<LogisticsSlotSnapshot>
        {
          new("Wood", 99, 50)
        }
      }
    };

    var bridge = new LogisticsBridgeService(() => active, () => snapshots, () => 10.0);
    Assert.That(bridge.IsLogisticsActive, Is.False);
    Assert.That(bridge.HasNearbyLogisticsNetwork(Vector3.zero, 10f), Is.False);
    Assert.That(bridge.CountAvailableItems(Vector3.zero, 10f, "Wood"), Is.EqualTo(0));
    Assert.That(bridge.TryRequestItemTransfer(Vector3.zero, new Vector3(100f, 0f, 0f), "Wood", 10), Is.False);
    Assert.That(bridge.DefaultTransferRadiusMeters, Is.GreaterThan(0f));
    Assert.That(bridge.EitrTransferBeamWidthScale, Is.GreaterThan(0f));

    active = true;
    LogisticsBridgeRegistry.Register(bridge);
    Assert.That(LogisticsBridgeRegistry.IsLogisticsActive, Is.True);
    Assert.That(bridge.HasNearbyLogisticsNetwork(new Vector3(float.NaN, 0f, 0f), 10f), Is.False);
    Assert.That(bridge.HasNearbyLogisticsNetwork(Vector3.zero, 0f), Is.False);
    Assert.That(bridge.HasNearbyLogisticsNetwork(Vector3.zero, 10f), Is.True);
    Assert.That(bridge.HasNearbyLogisticsNetwork(new Vector3(50f, 0f, 0f), 5f), Is.False);

    Assert.That(bridge.CountAvailableItems(Vector3.zero, 10f, ""), Is.EqualTo(0));
    Assert.That(bridge.CountAvailableItems(Vector3.zero, 10f, "Wood"), Is.EqualTo(40));
    Assert.That(bridge.CountAvailableItems(Vector3.zero, 10f, "Iron"), Is.EqualTo(0));

    Assert.That(bridge.TryRequestItemTransfer(Vector3.zero, new Vector3(100f, 0f, 0f), "Wood", 0), Is.False);
    Assert.That(bridge.TryRequestItemTransfer(Vector3.zero, new Vector3(100f, 0f, 0f), "Wood", 41), Is.False);
    Assert.That(bridge.TryRequestItemTransfer(Vector3.zero, new Vector3(50f, 0f, 0f), "Wood", 10), Is.False);
    Assert.That(bridge.TryRequestItemTransfer(Vector3.zero, new Vector3(100f, 0f, 0f), "Wood", 10), Is.True);

    Assert.That(LogisticsBridgeService.Instance.IsLogisticsActive, Is.False);
    var emptyBridge = new LogisticsBridgeService(() => true, () => null);
    Assert.That(emptyBridge.HasNearbyLogisticsNetwork(Vector3.zero, 10f), Is.False);
    Assert.That(emptyBridge.CountAvailableItems(Vector3.zero, 10f, "Wood"), Is.EqualTo(0));
  }

  [Test]
  public void LogisticsBridgeService_IsLogisticsCrate_AndRailQueries_CoverAllBranches()
  {
    var crateByName = new GameObject(LogisticsPrefabNames.SupplyCrate + "(Clone)");
    var regularGo = new GameObject("RegularChest");
    var parentCrate = new GameObject("ParentCrate");
    parentCrate.SetActive(false);
    parentCrate.AddComponent<LogisticsCrateComponent>();
    var childGo = new GameObject("ChildPart");
    childGo.transform.SetParent(parentCrate.transform, false);

    var snapshots = new Dictionary<string, LogisticsContainerSnapshot>
    {
      ["sup_rules"] = new()
      {
        CrateId = "sup_rules",
        Position = new Vector3(5f, 0f, 0f),
        Settings = new LogisticsCrateSettings
        {
          Role = LogisticsCrateRole.Supply,
          Enabled = true,
          ChannelId = "iron",
          ItemRules = new List<LogisticsItemRule>
          {
            new("Iron", targetQuantity: 15, minReserve: 5),
            new("Wood", targetQuantity: 0, minReserve: 0)
          }
        },
        Slots = new List<LogisticsSlotSnapshot> { new("Iron", 30, 50) }
      },
      ["sup_norules"] = new()
      {
        CrateId = "sup_norules",
        Position = new Vector3(2f, 0f, 0f),
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Supply, Enabled = true, ChannelId = "iron" },
        Slots = new List<LogisticsSlotSnapshot> { new("Iron", 8, 50) }
      },
      ["sup_far"] = new()
      {
        CrateId = "sup_far",
        Position = new Vector3(200f, 0f, 0f),
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Supply, Enabled = true, ChannelId = "iron" },
        Slots = new List<LogisticsSlotSnapshot> { new("Iron", 100, 50) }
      },
      ["dem_1"] = new()
      {
        CrateId = "dem_1",
        Position = new Vector3(3f, 0f, 0f),
        Settings = new LogisticsCrateSettings
        {
          Role = LogisticsCrateRole.Demand,
          Enabled = true,
          ChannelId = "iron",
          ItemRules = new List<LogisticsItemRule>
          {
            new("Iron", targetQuantity: 40),
            new("Stone", targetQuantity: 10)
          }
        },
        Slots = new List<LogisticsSlotSnapshot> { new("Iron", 12, 50) }
      },
      ["veh_cargo"] = new()
      {
        CrateId = "veh_cargo",
        Position = Vector3.zero,
        ParentVehicleId = 77,
        Width = 5,
        Height = 4,
        LastTransferTimeSeconds = 8.0,
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Buffer, Enabled = true, ChannelId = "iron" },
        Slots = new List<LogisticsSlotSnapshot>
        {
          new("Iron", 10, 50),
          new("Wood", 5, 50)
        }
      },
      ["veh_other_ch"] = new()
      {
        CrateId = "veh_other_ch",
        ParentVehicleId = 77,
        Width = 5,
        Height = 4,
        Settings = new LogisticsCrateSettings { Role = LogisticsCrateRole.Buffer, Enabled = true, ChannelId = "other" },
        Slots = new List<LogisticsSlotSnapshot> { new("Iron", 99, 50) }
      }
    };

    var bridge = new LogisticsBridgeService(() => true, () => snapshots, () => 10.0);

    Assert.Multiple(() =>
    {
      Assert.That(bridge.IsLogisticsCrate(null), Is.False);
      Assert.That(bridge.IsLogisticsCrate(crateByName), Is.True);
      Assert.That(bridge.IsLogisticsCrate(regularGo), Is.False);
      Assert.That(bridge.IsLogisticsCrate(childGo), Is.True);

      var supply = bridge.QueryStationSupply(Vector3.zero, "iron", "Iron", 30f);
      Assert.That(supply.AvailableCount, Is.EqualTo(23)); // 15 (capped from 30-5=25) + 8

      var demand = bridge.QueryStationDemand(Vector3.zero, "iron", "Iron", 30f);
      Assert.That(demand.UnmetDemandCount, Is.EqualTo(28)); // 40 - 12

      var cargo = bridge.QueryVehicleCargo(77, "iron", "Iron");
      Assert.That(cargo.AvailableCount, Is.EqualTo(10));
      Assert.That(cargo.TotalCapacity, Is.EqualTo(20));
      Assert.That(cargo.FillRatio, Is.EqualTo(0.1f).Within(0.001f));
      Assert.That(cargo.HasActiveTransfer, Is.True);

      Assert.That(bridge.QueryVehicleCargo(0, "iron", "Iron").TotalCapacity, Is.EqualTo(0));
      Assert.That(bridge.QueryStationSupply(new Vector3(float.NaN, 0f, 0f), "iron", "Iron", 30f).AvailableCount, Is.EqualTo(0));
    });

    var inactive = new LogisticsBridgeService(() => false, () => snapshots, () => 10.0);
    Assert.That(inactive.QueryStationSupply(Vector3.zero, "iron", "Iron", 30f).AvailableCount, Is.EqualTo(0));
    Assert.That(inactive.QueryStationDemand(Vector3.zero, "iron", "Iron", 30f).UnmetDemandCount, Is.EqualTo(0));
    Assert.That(inactive.QueryVehicleCargo(77, "iron", "Iron").TotalCapacity, Is.EqualTo(0));
  }

  [Test]
  public void LogisticsConfig_BindsEnableLogisticsPrefabsAndDefaults()
  {
    _tempConfigPath = Path.Combine(Path.GetTempPath(), $"vl_cfg_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_tempConfigPath, false) { SaveOnConfigSet = false };
    var logisticsConfig = new LogisticsConfig();
    logisticsConfig.OnBindConfig(cfg);

    Assert.That(LogisticsConfig.EnableLogisticsPrefabs.Value, Is.True);
    LogisticsConfig.EnableLogisticsPrefabs.Value = false;
    Assert.That(LogisticsConfig.EnableLogisticsPrefabs.Value, Is.False);
    LogisticsConfig.EnableLogisticsPrefabs.Value = true;

    var defaults = LogisticsConfig.BuildGlobalDefaults();
    Assert.That(defaults.DefaultTransferRadius, Is.GreaterThan(0f));

    Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Supply), Is.EqualTo((6, 4)));
    Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Demand), Is.EqualTo((6, 4)));
    Assert.That(LogisticsConfig.GetContainerDimensions(LogisticsCrateRole.Buffer), Is.EqualTo((6, 4)));
    Assert.That(LogisticsConfig.GetContainerDimensions((LogisticsCrateRole)99), Is.EqualTo((6, 4)));

    Assert.Multiple(() =>
    {
      Assert.That(LogisticsConfig.SupplyContainerWidth.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
      Assert.That(LogisticsConfig.SupplyContainerHeight.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
      Assert.That(LogisticsConfig.DemandContainerWidth.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
      Assert.That(LogisticsConfig.DemandContainerHeight.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
      Assert.That(LogisticsConfig.BufferContainerWidth.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
      Assert.That(LogisticsConfig.BufferContainerHeight.Description.Description, Does.Contain("Requires a game restart to apply the chest grid size update."));
    });
  }

  [Test]
  public void LogisticsUIPanel_ResolveText_ReturnsLocalizedOrFallback()
  {
    Assert.That(LogisticsUIPanel.ResolveText("Localized", "Fallback"), Is.EqualTo("Localized"));
    Assert.That(LogisticsUIPanel.ResolveText("   ", "Fallback"), Is.EqualTo("Fallback"));
    Assert.That(LogisticsUIPanel.ResolveText(null, "Fallback"), Is.EqualTo("Fallback"));
  }

  [Test]
  public void LogisticsPrefabs_MetadataAndEnabledChecks_WorkWithStubbedPieceManager()
  {
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(PieceManager), nameof(PieceManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(GetFakePieceManager)));
    _harmony.Patch(
      AccessTools.Method(typeof(PieceManager), nameof(PieceManager.GetPiece), new[] { typeof(string) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(FakeGetPiece)));

    _fakePieceManager = null;
    Assert.DoesNotThrow(LogisticsPrefabs.OnEnabledChange);

    _fakePieceManager = (PieceManager)RuntimeHelpers.GetUninitializedObject(typeof(PieceManager));
    var supplyGo = new GameObject("SupplyPieceGo");
    var supplyPieceComp = supplyGo.AddComponent<Piece>();
    supplyPieceComp.m_enabled = false;
    var fakePiece = (CustomPiece)RuntimeHelpers.GetUninitializedObject(typeof(CustomPiece));
    typeof(CustomPiece).GetField("<Piece>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(fakePiece, supplyPieceComp);
    PiecesByName[LogisticsPrefabNames.SupplyCrate] = fakePiece;

    var module = LogisticsPrefabs.Instance;
    Assert.Multiple(() =>
    {
      Assert.That(module.ModuleId, Is.EqualTo("VehicleLogistics"));
      Assert.That(module.ModGuid, Is.EqualTo(VehicleLogisticsPlugin.ModGuid));
      Assert.That(module.LoadOrder, Is.EqualTo(110));
      Assert.DoesNotThrow(LogisticsPrefabs.OnEnabledChange);
    });
    Assert.That(supplyPieceComp.m_enabled, Is.True);

    var onRecipeChanged = typeof(LogisticsPrefabs).GetMethod("OnRecipeEnabledChanged", BindingFlags.Static | BindingFlags.NonPublic)!;
    Assert.DoesNotThrow(() => onRecipeChanged.Invoke(null, new object[] { "NotALogisticsPrefab", false }));
    Assert.DoesNotThrow(() => onRecipeChanged.Invoke(null, new object[] { LogisticsPrefabNames.SupplyCrate, true }));

    // Full RegisterPrefabs coverage (clone path for Supply + fallback cube path for Demand/Buffer/Collector)
    AddedPieceNames.Clear();
    _fakePrefabManager = (PrefabManager)RuntimeHelpers.GetUninitializedObject(typeof(PrefabManager));
    _fakeRenderManager = (RenderManager)RuntimeHelpers.GetUninitializedObject(typeof(RenderManager));

    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(PrefabManager), nameof(PrefabManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(GetFakePrefabManager)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateClonedPrefab), new[] { typeof(string), typeof(GameObject) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnClonedGameObject)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabManager), nameof(PrefabManager.CreateEmptyPrefab), new[] { typeof(string), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnDummyGameObject)));
    _harmony.Patch(
      AccessTools.PropertyGetter(typeof(RenderManager), nameof(RenderManager.Instance)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(GetFakeRenderManager)));
    _harmony.Patch(
      AccessTools.Method(typeof(RenderManager), nameof(RenderManager.Render), new[] { typeof(GameObject), typeof(Quaternion) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnZeroSprite)));
    _harmony.Patch(
      AccessTools.Method(typeof(GameObject), nameof(GameObject.CreatePrimitive)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnFakeCube)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddNetViewWithPersistence)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnFakeNetView)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.AddPieceForPrefab), new[] { typeof(string), typeof(GameObject) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnFakePiece)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.SetWearNTear)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnFakeWnt)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryHelpers), nameof(PrefabRegistryHelpers.FixCollisionLayers)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.GetPieceTableName)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnEmptyPieceTableName)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.SetCategoryName)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnSameString)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRecipeConfig), nameof(PrefabRecipeConfig.GetRequirements)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnEmptyReqs)));
    _harmony.Patch(
      AccessTools.Method(typeof(PrefabRegistryController), nameof(PrefabRegistryController.AddPiece), new[] { typeof(CustomPiece), typeof(bool) }),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(CaptureAddPiece)));
    _harmony.Patch(
      AccessTools.Method(typeof(UnityEngine.U2D.SpriteAtlas), nameof(UnityEngine.U2D.SpriteAtlas.GetSprite)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnZeroSprite)));
    foreach (var m in typeof(CustomPiece).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
    {
      if (m.Name == "ApplyPieceConfig")
      {
        _harmony.Patch(m, prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip)));
      }
    }
    var containerAwake = AccessTools.Method(typeof(Container), "Awake");
    if (containerAwake != null)
    {
      _harmony.Patch(containerAwake, prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip)));
    }
    var addPieceCategory = AccessTools.Method(typeof(PieceManager), nameof(PieceManager.AddPieceCategory), new[] { typeof(string) });
    if (addPieceCategory != null)
    {
      _harmony.Patch(addPieceCategory, prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(Skip)));
    }

    var prevWoodFloor = LoadValheimAssets.woodFloorPiece;
    var prevAtlas = LoadValheimVehicleAssets.VehicleSprites;
    var prevSupplyAsset = LoadValheimVehicleAssets.StorageSupply;
    var woodFloorGo = new GameObject("WoodFloor");
    var woodFloorPiece = woodFloorGo.AddComponent<Piece>();
    try
    {
      LoadValheimAssets.woodFloorPiece = woodFloorPiece;
      LoadValheimVehicleAssets.VehicleSprites = (UnityEngine.U2D.SpriteAtlas)RuntimeHelpers.GetUninitializedObject(typeof(UnityEngine.U2D.SpriteAtlas));
      LoadValheimVehicleAssets.StorageSupply = new GameObject("SupplyTemplate");
      LoadValheimVehicleAssets.StorageDemand = null!;
      LoadValheimVehicleAssets.StorageBuffer = null!;
      LoadValheimVehicleAssets.StorageCollector = null!;

      LogisticsPrefabs.ResetListenerForTests();
      LogisticsPrefabs.Instance.OnRegister();
      Assert.That(AddedPieceNames, Has.Count.EqualTo(4));
      Assert.That(AddedPieceNames, Does.Contain(LogisticsPrefabNames.SupplyCrate));
      Assert.That(AddedPieceNames, Does.Contain(LogisticsPrefabNames.DemandCrate));
      Assert.That(AddedPieceNames, Does.Contain(LogisticsPrefabNames.BufferCrate));
      Assert.That(AddedPieceNames, Does.Contain(LogisticsPrefabNames.CollectorCrate));
    }
    finally
    {
      LoadValheimAssets.woodFloorPiece = prevWoodFloor;
      LoadValheimVehicleAssets.VehicleSprites = prevAtlas;
      LoadValheimVehicleAssets.StorageSupply = prevSupplyAsset;
      LogisticsPrefabs.ResetListenerForTests();
    }
  }

  [Test]
  public void LogisticsManager_EitrConsumptionReservationAndDockedCheck_WorkViaRegistries()
  {
    var crateZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var uidField = typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    var uid = new ZDOID(42L, 100u);
    uidField.SetValue(crateZdo, uid);

    PowerServiceRegistry.Reset();
    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(null, 5f), Is.True);
    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, 0f), Is.True);
    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, float.NaN), Is.True);
    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, 5f), Is.True);

    var mockService = Substitute.For<IPowerService>();
    mockService.IsPowerSystemActive.Returns(true);
    mockService.TryConsumeNetworkEnergy("net_a", 5f).Returns(true);
    mockService.TryConsumeNetworkEnergy("net_a", 99f).Returns(false);

    PowerEnergyReservation? fakeRes = new PowerEnergyReservation("net_a", 5f, 5f, false);
    mockService.TryReserveNetworkEnergy("net_a", 5f, out Arg.Any<PowerEnergyReservation?>())
      .Returns(call => { call[2] = fakeRes; return true; });
    mockService.TryReserveNetworkEnergy("net_b", 5f, out Arg.Any<PowerEnergyReservation?>())
      .Returns(call => { call[2] = fakeRes; return true; });

    PowerServiceRegistry.Register(mockService);

    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(null, 5f), Is.False);
    Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, 5f), Is.False);

    var netIdHash = PowerPrefabNames.GetStableHashCode(PowerZdoVars.PowerSystem_NetworkId);
    var srcZdo = crateZdo;
    var dstZdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var dstUid = new ZDOID(42L, 101u);
    uidField.SetValue(dstZdo, dstUid);

    try
    {
      ZDOExtraData.Set(uid, netIdHash, "net_a");
      Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, 5f), Is.True);
      Assert.That(LogisticsManager.TryConsumeEitrFromCrateNetwork(crateZdo, 99f), Is.False);

      var reserveMethod = typeof(LogisticsManager).GetMethod("TryReserveEitrForTransfer", BindingFlags.Static | BindingFlags.NonPublic)!;
      var refundMethod = typeof(LogisticsManager).GetMethod("RefundReservedEitr", BindingFlags.Static | BindingFlags.NonPublic)!;
      var defaults = new LogisticsGlobalDefaults { RequireEitrPower = true, EitrCostPerTransfer = 5f, RequireBothCratesPowered = false };

      ZDOExtraData.Set(dstUid, netIdHash, "net_b");

      var args = new object?[] { srcZdo, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.True);
      refundMethod.Invoke(null, new object?[] { args[3] });
      mockService.Received(1).RefundReservation(fakeRes);

      // Fallback to destination when source unpowered
      var unpoweredSrc = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
      var unpoweredUid = new ZDOID(42L, 102u);
      uidField.SetValue(unpoweredSrc, unpoweredUid);
      args = new object?[] { unpoweredSrc, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.True);

      // RequireBothCratesPowered rejects missing source
      defaults.RequireBothCratesPowered = true;
      args = new object?[] { unpoweredSrc, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.False);
      args = new object?[] { srcZdo, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.True);

      // Zero cost & inactive power service return true
      defaults.EitrCostPerTransfer = 0f;
      args = new object?[] { srcZdo, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.True);
      refundMethod.Invoke(null, new object?[] { null });

      defaults.EitrCostPerTransfer = 5f;
      PowerServiceRegistry.Reset();
      args = new object?[] { srcZdo, dstZdo, defaults, null };
      Assert.That((bool)reserveMethod.Invoke(null, args)!, Is.True);
    }
    finally
    {
      ZDOExtraData.Release(crateZdo, uid);
      ZDOExtraData.Release(dstZdo, dstUid);
    }

    // Docked check delegates through LogisticsBridgeRegistry
    var mgr = (LogisticsManager)RuntimeHelpers.GetUninitializedObject(typeof(LogisticsManager));
    var dockedDict = new Dictionary<int, bool> { [11] = true };
    typeof(LogisticsManager).GetField("_vehicleDockedStates", BindingFlags.Instance | BindingFlags.NonPublic)!
      .SetValue(mgr, dockedDict);
    var isDocked = typeof(LogisticsManager).GetMethod("IsVehicleDocked", BindingFlags.Instance | BindingFlags.NonPublic)!;

    Assert.That((bool)isDocked.Invoke(mgr, new object[] { 11 })!, Is.True);
    Assert.That((bool)isDocked.Invoke(mgr, new object[] { 22 })!, Is.False);

    LogisticsBridgeRegistry.RegisterDockedVehicleProvider(id => id == 22);
    Assert.That((bool)isDocked.Invoke(mgr, new object[] { 22 })!, Is.True);
  }

  [Test]
  public void LogisticsCrateZdoCodec_MigrateIfNeeded_HandlesNullAndValidZdo()
  {
    Assert.That(LogisticsCrateZdoCodec.MigrateIfNeeded(null), Is.EqualTo(0));
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
      ?.SetValue(zdo, new ZDOID(12L, 34u));
    _harmony.Patch(
      AccessTools.Method(typeof(ZDO), nameof(ZDO.IsValid)),
      prefix: new HarmonyMethod(typeof(VehicleLogisticsPluginTests), nameof(ReturnTrue)));
    Assert.That(LogisticsCrateZdoCodec.MigrateIfNeeded(zdo), Is.EqualTo(0));
  }

  [Test]
  public void LogisticsSlotSnapshotHelper_HandlesNullAndPopulatesTarget()
  {
    var target = new List<LogisticsSlotSnapshot> { new("Old", 1, 1) };
    LogisticsSlotSnapshotHelper.PopulateSlotSnapshots(null, target);
    Assert.That(target, Is.Empty);

    var inv = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory));
    var itemsField = typeof(Inventory).GetField("m_inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    var woodDrop = new GameObject("Wood");
    var validItem = new ItemDrop.ItemData
    {
      m_dropPrefab = woodDrop,
      m_stack = 12,
      m_quality = 2,
      m_variant = 1,
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood", m_maxStackSize = 50 },
      m_customData = new Dictionary<string, string> { ["k"] = "v" }
    };
    var emptyItem = new ItemDrop.ItemData { m_stack = 0 };
    var unnamedItem = new ItemDrop.ItemData { m_stack = 5 };
    itemsField.SetValue(inv, new List<ItemDrop.ItemData> { null!, emptyItem, unnamedItem, validItem });

    LogisticsSlotSnapshotHelper.PopulateSlotSnapshots(inv, target);
    Assert.That(target, Has.Count.EqualTo(1));
    Assert.Multiple(() =>
    {
      Assert.That(target[0].ItemPrefabName, Is.EqualTo("Wood"));
      Assert.That(target[0].Stack, Is.EqualTo(12));
      Assert.That(target[0].MaxStackSize, Is.EqualTo(50));
      Assert.That(target[0].Quality, Is.EqualTo(2));
      Assert.That(target[0].Variant, Is.EqualTo(1));
      Assert.That(target[0].HasCustomData, Is.True);
    });
  }

  [Test]
  public void VehicleLogisticsAssembly_HasMajorPinnedVersion_AndTranslationsInitialize()
  {
    Assert.That(typeof(VehicleLogisticsPlugin).Assembly.GetName().Name, Is.EqualTo("VehicleLogistics"));
    Assert.That(typeof(VehicleLogisticsPlugin).Assembly.GetName().Version, Is.EqualTo(new System.Version(7, 0, 0, 0)));

    Zolantris.ModUtils.LocalizationHelper.Reset();
    VehicleLogistics.Integrations.LogisticsTranslations.Initialize("src/VehicleLogistics/Assets/Translations");
    Assert.That(VehicleLogistics.Integrations.LogisticsTranslations.LogisticsTitle, Is.EqualTo("Logistics"));
    Assert.That(VehicleLogistics.Integrations.LogisticsTranslations.CloseLabel, Is.EqualTo("Close"));
    Assert.That(
      Zolantris.ModUtils.LocalizationHelper.ValidateTranslationClass(typeof(VehicleLogistics.Integrations.LogisticsTranslations)),
      Is.Empty);
    Zolantris.ModUtils.LocalizationHelper.Reset();
  }
}
