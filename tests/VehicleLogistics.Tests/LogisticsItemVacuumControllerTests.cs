using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.BepInExConfig;
using ValheimVehicles.Integrations.Logistics;
using ValheimVehicles.RPC;
using ValheimVehicles.SharedScripts.Logistics;
using Zolantris.ModUtils;
using Zolantris.ModUtils.Interfaces;
using Zolantris.ModUtils.Power;

namespace VehicleLogistics.Tests;

[TestFixture]
[NonParallelizable]
public class LogisticsItemVacuumControllerTests
{
  private sealed class FakeNetViewState
  {
    public bool IsValid = true;
    public bool IsOwner = true;
    public ZDO? Zdo;
    public int ClaimOwnershipCalls;
  }

  private sealed class FakeContainerState
  {
    public bool IsInUse;
    public Inventory? Inventory;
  }

  private sealed class FakeInventoryState
  {
    public int Width = 6;
    public int Height = 4;
    public List<ItemDrop.ItemData> Items = new();
    public List<ItemDrop.ItemData> AddedItems = new();
    public bool AddItemResult = true;
  }

  private readonly struct SpawnPullBeamCall
  {
    public readonly Vector3 CrateConnectionPos;
    public readonly Vector3 ItemStartPos;
    public readonly string ItemLabel;
    public readonly float Duration;

    public SpawnPullBeamCall(Vector3 crateConnectionPos, Vector3 itemStartPos, string itemLabel, float duration)
    {
      CrateConnectionPos = crateConnectionPos;
      ItemStartPos = itemStartPos;
      ItemLabel = itemLabel;
      Duration = duration;
    }
  }

  private static readonly FieldInfo ZdoUidField =
    typeof(ZDO).GetField("m_uid", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    AccessTools.Field(typeof(ZNetScene), "s_instance") ?? AccessTools.Field(typeof(ZNetScene), "m_instance")!;
  private static readonly FieldInfo PoolInstanceField =
    typeof(LogisticsTransferVisualPool).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;

  private static readonly Dictionary<ZNetView, FakeNetViewState> NetViewStates = new();
  private static readonly Dictionary<Container, FakeContainerState> ContainerStates = new();
  private static readonly Dictionary<Inventory, FakeInventoryState> InventoryStates = new();
  private static readonly Dictionary<ItemDrop, int> SetStackCalls = new();
  private static readonly Dictionary<GameObject, string> PrefabNameOverrides = new();
  private static readonly List<GameObject> DestroyedGameObjects = new();
  private static readonly List<SpawnPullBeamCall> SpawnBeamCalls = new();
  private static readonly List<List<LogisticsCollectorPullVisualEvent>> BroadcastPullBatches = new();

  private static Collider?[] _overlapResults = Array.Empty<Collider?>();
  private static int _lastOverlapMask;
  private static int _fakeItemLayerMask = 1 << 13;
  private static uint _nextZdoSeq = 1;

  private UnityTestHarness _harness = null!;
  private Harmony _harmony = null!;
  private string _cfgPath = string.Empty;
  private Dictionary<string, ConfigEntryBase?> _prevConfigSnapshot = null!;
  private HashSet<string> _boundKeys = null!;
  private List<string> _prevBoundKeys = null!;
  private object? _prevZNetScene;
  private object? _prevPoolInstance;
  private readonly List<(ZDO zdo, ZDOID uid)> _allocatedZdos = new();

  [SetUp]
  public void SetUp()
  {
    _harness = new UnityTestHarness();
    _harness.UseModule(new UnityMathAndHierarchyModule());
    _harness.UseModule(new UnityRenderingHarnessModule());
    _harness.RegisterProperty<Rigidbody, bool>(nameof(Rigidbody.isKinematic));
    _harness.Registry.TimeSeconds = 10f;
    _harness.Registry.DeltaTime = 0.1f;

    _harmony = new Harmony($"test.logisticsvacuum.{Guid.NewGuid():N}");

    NetViewStates.Clear();
    ContainerStates.Clear();
    InventoryStates.Clear();
    SetStackCalls.Clear();
    PrefabNameOverrides.Clear();
    DestroyedGameObjects.Clear();
    SpawnBeamCalls.Clear();
    BroadcastPullBatches.Clear();
    _overlapResults = Array.Empty<Collider?>();
    _lastOverlapMask = 0;
    _fakeItemLayerMask = 1 << 13;

    _prevZNetScene = ZNetSceneInstanceField.GetValue(null);
    _prevPoolInstance = PoolInstanceField.GetValue(null);
    PowerServiceRegistry.Reset();

    _prevConfigSnapshot = new Dictionary<string, ConfigEntryBase?>();
    foreach (var field in typeof(LogisticsConfig).GetFields(BindingFlags.Static | BindingFlags.Public))
    {
      if (typeof(ConfigEntryBase).IsAssignableFrom(field.FieldType))
      {
        _prevConfigSnapshot[field.Name] = (ConfigEntryBase?)field.GetValue(null);
      }
    }

    _cfgPath = Path.Combine(Path.GetTempPath(), $"vl_vacuum_{Guid.NewGuid():N}.cfg");
    var cfg = new ConfigFile(_cfgPath, false) { SaveOnConfigSet = false };
    var boundKeysField = typeof(BepInExConfigUtils).GetField("BoundKeys", BindingFlags.Static | BindingFlags.NonPublic)!;
    _boundKeys = (HashSet<string>)boundKeysField.GetValue(null)!;
    _prevBoundKeys = new List<string>(_boundKeys);
    _boundKeys.Clear();
    new LogisticsConfig().OnBindConfig(cfg);

    LogisticsConfig.RequireEitrPower.Value = false;
    LogisticsConfig.DefaultTransferIntervalSeconds.Value = 1.0f;
    LogisticsConfig.DefaultTransferRadius.Value = 15.0f;
    LogisticsConfig.DefaultStacksPerTransfer.Value = 4;
    LogisticsConfig.CollectorBasePullDurationSeconds.Value = 0.5f;
    LogisticsConfig.CollectorPullDurationPerMeterSeconds.Value = 0.0f;

    PatchBoundaries();
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var (zdo, uid) in _allocatedZdos)
    {
      ZDOExtraData.Release(zdo, uid);
    }
    _allocatedZdos.Clear();

    PowerServiceRegistry.Reset();
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    PoolInstanceField.SetValue(null, _prevPoolInstance);

    NetViewStates.Clear();
    ContainerStates.Clear();
    InventoryStates.Clear();
    SetStackCalls.Clear();
    PrefabNameOverrides.Clear();
    DestroyedGameObjects.Clear();
    SpawnBeamCalls.Clear();
    BroadcastPullBatches.Clear();
    _overlapResults = Array.Empty<Collider?>();

    _boundKeys.Clear();
    foreach (var k in _prevBoundKeys) _boundKeys.Add(k);
    foreach (var kvp in _prevConfigSnapshot)
    {
      typeof(LogisticsConfig).GetField(kvp.Key, BindingFlags.Static | BindingFlags.Public)?.SetValue(null, kvp.Value);
    }
    if (!string.IsNullOrEmpty(_cfgPath) && File.Exists(_cfgPath))
    {
      File.Delete(_cfgPath);
    }

    _harmony.UnpatchAll(_harmony.Id);
    _harness.Dispose();
  }

  private void PatchBoundaries()
  {
    var skip = new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Skip));
    TryPatch(AccessTools.Method(typeof(ZNetView), "Awake"), skip);
    TryPatch(AccessTools.Method(typeof(ZNetView), "OnDestroy"), skip);
    TryPatch(AccessTools.Method(typeof(Container), "Awake"), skip);
    TryPatch(AccessTools.Method(typeof(Container), "OnDestroy"), skip);
    TryPatch(AccessTools.Method(typeof(ItemDrop), "Awake"), skip);
    TryPatch(AccessTools.Method(typeof(ZDO), "IncreaseDataRevision"), skip);

    TryPatch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsValid)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ZNetView_IsValid)));
    TryPatch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.IsOwner)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ZNetView_IsOwner)));
    TryPatch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.GetZDO)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ZNetView_GetZDO)));
    TryPatch(
      AccessTools.Method(typeof(ZNetView), nameof(ZNetView.ClaimOwnership)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ZNetView_ClaimOwnership)));

    TryPatch(
      AccessTools.Method(typeof(Container), nameof(Container.IsInUse)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Container_IsInUse)));
    TryPatch(
      AccessTools.Method(typeof(Container), nameof(Container.GetInventory)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Container_GetInventory)));

    TryPatch(
      AccessTools.Method(typeof(Inventory), nameof(Inventory.GetWidth)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Inventory_GetWidth)));
    TryPatch(
      AccessTools.Method(typeof(Inventory), nameof(Inventory.GetHeight)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Inventory_GetHeight)));
    TryPatch(
      AccessTools.Method(typeof(Inventory), nameof(Inventory.GetAllItems), Type.EmptyTypes),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Inventory_GetAllItems)));
    TryPatch(
      AccessTools.Method(typeof(Inventory), nameof(Inventory.AddItem), new[] { typeof(ItemDrop.ItemData) }),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Inventory_AddItem)));

    TryPatch(
      AccessTools.Method(typeof(ItemDrop), nameof(ItemDrop.SetStack)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ItemDrop_SetStack)));

    TryPatch(
      AccessTools.Method(typeof(LayerMask), nameof(LayerMask.GetMask), new[] { typeof(string[]) }),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(LayerMask_GetMask)));
    TryPatch(
      AccessTools.Method(typeof(Physics), nameof(Physics.OverlapSphereNonAlloc),
        new[] { typeof(Vector3), typeof(float), typeof(Collider[]), typeof(int), typeof(QueryTriggerInteraction) }),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Physics_OverlapSphereNonAlloc)));
    var utilsType = AccessTools.TypeByName("Utils");
    if (utilsType != null)
    {
      TryPatch(
        AccessTools.Method(utilsType, "GetPrefabName", new[] { typeof(GameObject) }),
        new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(Utils_GetPrefabName)));
    }
    TryPatch(
      AccessTools.Method(typeof(ZNetScene), nameof(ZNetScene.Destroy)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(ZNetScene_Destroy)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsTransferVisualPool), nameof(LogisticsTransferVisualPool.SpawnCollectorPullBeam)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(VisualPool_SpawnCollectorPullBeam)));
    TryPatch(
      AccessTools.Method(typeof(LogisticsRPC), nameof(LogisticsRPC.BroadcastCollectorPullVisuals)),
      new HarmonyMethod(typeof(LogisticsItemVacuumControllerTests), nameof(LogisticsRPC_BroadcastCollectorPullVisuals)));
  }

  private void TryPatch(MethodBase? target, HarmonyMethod prefix)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: prefix);
    }
  }

  private static bool Skip() => false;

  private static bool ZNetView_IsValid(ZNetView __instance, ref bool __result)
  {
    __result = NetViewStates.TryGetValue(__instance, out var state) && state.IsValid;
    return false;
  }

  private static bool ZNetView_IsOwner(ZNetView __instance, ref bool __result)
  {
    __result = NetViewStates.TryGetValue(__instance, out var state) && state.IsOwner;
    return false;
  }

  private static bool ZNetView_GetZDO(ZNetView __instance, ref ZDO? __result)
  {
    __result = NetViewStates.TryGetValue(__instance, out var state) ? state.Zdo : null;
    return false;
  }

  private static bool ZNetView_ClaimOwnership(ZNetView __instance)
  {
    if (NetViewStates.TryGetValue(__instance, out var state))
    {
      state.ClaimOwnershipCalls++;
      state.IsOwner = true;
    }
    return false;
  }

  private static bool Container_IsInUse(Container __instance, ref bool __result)
  {
    __result = ContainerStates.TryGetValue(__instance, out var state) && state.IsInUse;
    return false;
  }

  private static bool Container_GetInventory(Container __instance, ref Inventory? __result)
  {
    __result = ContainerStates.TryGetValue(__instance, out var state) ? state.Inventory : null;
    return false;
  }

  private static bool Inventory_GetWidth(Inventory __instance, ref int __result)
  {
    __result = InventoryStates.TryGetValue(__instance, out var state) ? state.Width : 0;
    return false;
  }

  private static bool Inventory_GetHeight(Inventory __instance, ref int __result)
  {
    __result = InventoryStates.TryGetValue(__instance, out var state) ? state.Height : 0;
    return false;
  }

  private static bool Inventory_GetAllItems(Inventory __instance, ref List<ItemDrop.ItemData> __result)
  {
    __result = InventoryStates.TryGetValue(__instance, out var state) ? state.Items : new List<ItemDrop.ItemData>();
    return false;
  }

  private static bool Inventory_AddItem(Inventory __instance, ItemDrop.ItemData item, ref bool __result)
  {
    if (!InventoryStates.TryGetValue(__instance, out var state) || !state.AddItemResult)
    {
      __result = false;
      return false;
    }
    state.AddedItems.Add(item);
    state.Items.Add(item);
    __result = true;
    return false;
  }

  private static bool ItemDrop_SetStack(ItemDrop __instance, int stack)
  {
    SetStackCalls[__instance] = stack;
    if (__instance.m_itemData != null)
    {
      __instance.m_itemData.m_stack = stack;
    }
    return false;
  }

  private static bool LayerMask_GetMask(ref int __result)
  {
    __result = _fakeItemLayerMask;
    return false;
  }

  private static bool Physics_OverlapSphereNonAlloc(
    Collider[] results,
    int layerMask,
    ref int __result)
  {
    _lastOverlapMask = layerMask;
    var count = Math.Min(_overlapResults.Length, results.Length);
    for (var i = 0; i < count; i++)
    {
      results[i] = _overlapResults[i]!;
    }
    __result = count;
    return false;
  }

  private static bool Utils_GetPrefabName(GameObject gameObject, ref string __result)
  {
    if (gameObject != null && PrefabNameOverrides.TryGetValue(gameObject, out var overridden))
    {
      __result = overridden;
      return false;
    }
    __result = gameObject != null ? gameObject.name.Replace("(Clone)", string.Empty) : string.Empty;
    return false;
  }

  private static bool ZNetScene_Destroy(GameObject go)
  {
    DestroyedGameObjects.Add(go);
    return false;
  }

  private static bool VisualPool_SpawnCollectorPullBeam(
    Vector3 crateConnectionPos,
    Vector3 itemStartPos,
    string itemLabel,
    float duration)
  {
    SpawnBeamCalls.Add(new SpawnPullBeamCall(crateConnectionPos, itemStartPos, itemLabel, duration));
    return false;
  }

  private static bool LogisticsRPC_BroadcastCollectorPullVisuals(
    IReadOnlyList<LogisticsCollectorPullVisualEvent> events)
  {
    BroadcastPullBatches.Add(events != null ? new List<LogisticsCollectorPullVisualEvent>(events) : new List<LogisticsCollectorPullVisualEvent>());
    return false;
  }

  private ZDO CreateZdo(long userId = 100L)
  {
    var zdo = (ZDO)RuntimeHelpers.GetUninitializedObject(typeof(ZDO));
    var uid = new ZDOID(userId, _nextZdoSeq++);
    ZdoUidField.SetValue(zdo, uid);
    _allocatedZdos.Add((zdo, uid));
    return zdo;
  }

  private static void InvokeLifecycle(object component, string methodName)
  {
    component.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);
  }

  private (
    GameObject go,
    LogisticsItemVacuumController vacuum,
    LogisticsCrateComponent crate,
    FakeNetViewState nvState,
    FakeContainerState containerState,
    FakeInventoryState invState) CreateCollectorCrate(
    LogisticsCrateRole role = LogisticsCrateRole.Collector,
    bool enabled = true,
    bool isOwner = true,
    bool isValid = true,
    bool withConnectionPoint = true)
  {
    var go = new GameObject("ValheimVehicles_CollectorCrate");
    go.SetActive(false);

    if (withConnectionPoint)
    {
      var conn = new GameObject(LogisticsCrateComponent.ConnectionPointChildName);
      conn.transform.SetParent(go.transform, false);
      conn.transform.localPosition = new Vector3(0f, 1.5f, 0f);
    }

    var crate = go.AddComponent<LogisticsCrateComponent>();
    crate.DefaultRole = role;

    var container = go.AddComponent<Container>();
    var inventory = (Inventory)RuntimeHelpers.GetUninitializedObject(typeof(Inventory));
    var invState = new FakeInventoryState();
    InventoryStates[inventory] = invState;
    var containerState = new FakeContainerState { Inventory = inventory };
    ContainerStates[container] = containerState;

    var nv = go.AddComponent<ZNetView>();
    var zdo = CreateZdo(1L);
    LogisticsCrateZdoCodec.WriteSettings(zdo, new LogisticsCrateSettings
    {
      Role = role,
      Enabled = enabled
    });
    var nvState = new FakeNetViewState { IsValid = isValid, IsOwner = isOwner, Zdo = zdo };
    NetViewStates[nv] = nvState;

    var vacuum = go.AddComponent<LogisticsItemVacuumController>();
    InvokeLifecycle(crate, "Awake");
    InvokeLifecycle(vacuum, "Awake");

    return (go, vacuum, crate, nvState, containerState, invState);
  }

  private (
    GameObject go,
    BoxCollider col,
    ItemDrop drop,
    FakeNetViewState nvState,
    Rigidbody? rb) CreateGroundDrop(
    string prefabName,
    int stack,
    Vector3 position,
    int maxStack = 50,
    bool useDropPrefab = true,
    bool addRigidbody = true,
    bool initialKinematic = false,
    bool isOwner = true,
    bool isValid = true,
    bool includeZdo = true,
    int quality = 1,
    int variant = 0,
    Dictionary<string, string>? customData = null)
  {
    var go = new GameObject(prefabName);
    go.transform.position = position;
    var col = go.AddComponent<BoxCollider>();
    var drop = go.AddComponent<ItemDrop>();
    drop.m_itemData = new ItemDrop.ItemData
    {
      m_stack = stack,
      m_quality = quality,
      m_variant = variant,
      m_shared = new ItemDrop.ItemData.SharedData { m_name = $"$item_{prefabName}", m_maxStackSize = maxStack },
      m_dropPrefab = useDropPrefab ? new GameObject(prefabName) : null,
      m_customData = customData ?? new Dictionary<string, string>()
    };

    var nv = go.AddComponent<ZNetView>();
    var nvState = new FakeNetViewState
    {
      IsValid = isValid,
      IsOwner = isOwner,
      Zdo = includeZdo ? CreateZdo(2L) : null
    };
    NetViewStates[nv] = nvState;

    Rigidbody? rb = null;
    if (addRigidbody)
    {
      rb = go.AddComponent<Rigidbody>();
      rb.isKinematic = initialKinematic;
    }

    return (go, col, drop, nvState, rb);
  }

  private void AttachVisualPoolInstance()
  {
    var poolGo = new GameObject("VisualPoolStub");
    var pool = poolGo.AddComponent<LogisticsTransferVisualPool>();
    PoolInstanceField.SetValue(null, pool);
  }

  [Test]
  public void Awake_UsesItemLayerMaskAndFallsBackToAllLayersWhenZero()
  {
    _fakeItemLayerMask = 1 << 13;
    var (_, vacuumWithMask, _, _, _, _) = CreateCollectorCrate();
    InvokeLifecycle(vacuumWithMask, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(1 << 13));

    _fakeItemLayerMask = 0;
    _harness.Registry.TimeSeconds += 5f;
    var (_, vacuumFallback, _, _, _, _) = CreateCollectorCrate();
    InvokeLifecycle(vacuumFallback, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(~0));
  }

  [Test]
  public void Update_EarlyReturnsWhenUnwiredInvalidNotOwnerNullZdoOrBeforeNextTick()
  {
    var bareGo = new GameObject("BareVacuum");
    var bareVacuum = bareGo.AddComponent<LogisticsItemVacuumController>();
    Assert.DoesNotThrow(() => InvokeLifecycle(bareVacuum, "Update"));

    var (_, vacuum, _, nvState, _, _) = CreateCollectorCrate(isValid: false);
    InvokeLifecycle(vacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    nvState.IsValid = true;
    nvState.IsOwner = false;
    InvokeLifecycle(vacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    nvState.IsOwner = true;
    var savedZdo = nvState.Zdo;
    nvState.Zdo = null;
    InvokeLifecycle(vacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    // First valid tick sets _nextTickTime; immediate second tick is throttled
    nvState.Zdo = savedZdo;
    InvokeLifecycle(vacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(1 << 13));

    _lastOverlapMask = 0;
    _harness.Registry.TimeSeconds += 0.2f;
    InvokeLifecycle(vacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));
  }

  [Test]
  public void Update_EarlyReturnsWhenDisabledWrongRoleContainerInUseOrNullInventory()
  {
    // Disabled crate
    var (_, disabledVacuum, _, _, _, _) = CreateCollectorCrate(enabled: false);
    InvokeLifecycle(disabledVacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    // Wrong role (Supply instead of Collector)
    var (_, supplyVacuum, _, _, _, _) = CreateCollectorCrate(role: LogisticsCrateRole.Supply);
    InvokeLifecycle(supplyVacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    // Container in use
    var (_, inUseVacuum, _, _, inUseContainer, _) = CreateCollectorCrate();
    inUseContainer.IsInUse = true;
    InvokeLifecycle(inUseVacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));

    // Null inventory
    var (_, nullInvVacuum, _, _, nullInvContainer, _) = CreateCollectorCrate();
    nullInvContainer.Inventory = null;
    InvokeLifecycle(nullInvVacuum, "Update");
    Assert.That(_lastOverlapMask, Is.EqualTo(0));
  }

  [Test]
  public void Update_FiltersInvalidCandidatesDeduplicatesAndUsesFallbackPrefabName()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, _) = CreateCollectorCrate();

    var noDropGo = new GameObject("NoDrop");
    var noDropCol = noDropGo.AddComponent<BoxCollider>();

    var nullData = CreateGroundDrop("NullData", 1, new Vector3(1f, 0f, 0f));
    nullData.drop.m_itemData = null!;

    var zeroStack = CreateGroundDrop("ZeroStack", 0, new Vector3(1f, 0f, 0f));
    var invalidNv = CreateGroundDrop("InvalidNv", 5, new Vector3(1f, 0f, 0f), isValid: false);
    var nullZdo = CreateGroundDrop("NullZdo", 5, new Vector3(1f, 0f, 0f), includeZdo: false);

    var emptyName = CreateGroundDrop("EmptyName", 5, new Vector3(1f, 0f, 0f), useDropPrefab: false);
    PrefabNameOverrides[emptyName.go] = string.Empty;

    var validFallback = CreateGroundDrop("Stone(Clone)", 4, new Vector3(2f, 0f, 0f), useDropPrefab: false);
    var duplicateCol = validFallback.go.AddComponent<BoxCollider>();

    // Only invalid candidates first -> exits at _candidateScratch.Count == 0
    _overlapResults = new Collider?[]
    {
      null,
      noDropCol,
      nullData.col,
      zeroStack.col,
      invalidNv.col,
      nullZdo.col,
      emptyName.col
    };
    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Is.Empty);

    // Valid fallback + duplicate collider -> pulls exactly once with "Stone"
    _harness.Registry.TimeSeconds += 2f;
    _overlapResults = new Collider?[] { validFallback.col, duplicateCol };
    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Has.Count.EqualTo(1));
    Assert.That(SpawnBeamCalls[0].ItemLabel, Is.EqualTo("+4 Stone"));

    // Next tick sees same item already in _activePullIds -> deduplicated, no second pull
    _harness.Registry.TimeSeconds += 2f;
    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Has.Count.EqualTo(1));
  }

  [Test]
  public void Update_ReturnsEarlyWhenPlannerOrdersEmpty()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    invState.Width = 1;
    invState.Height = 1;
    invState.Items.Add(new ItemDrop.ItemData
    {
      m_stack = 50,
      m_dropPrefab = new GameObject("Wood"),
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood", m_maxStackSize = 50 }
    });

    var stone = CreateGroundDrop("Stone", 10, new Vector3(2f, 0f, 0f));
    _overlapResults = new Collider?[] { stone.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Is.Empty);
    Assert.That(stone.rb!.isKinematic, Is.False);
  }

  [Test]
  public void Update_ClaimsOwnershipConsumesEitrStopsOnShortageAndSpawnsPullBeam()
  {
    AttachVisualPoolInstance();
    LogisticsConfig.RequireEitrPower.Value = true;
    LogisticsConfig.CollectorEitrCostPerStack.Value = 5f;
    LogisticsConfig.CollectorEitrCostPerMeter.Value = 0f;

    var mockPower = Substitute.For<IPowerService>();
    mockPower.IsPowerSystemActive.Returns(true);
    mockPower.TryConsumeNetworkEnergy("net_collector", 5f).Returns(true, false);
    PowerServiceRegistry.Register(mockPower);

    var (_, vacuum, _, crateNv, _, _) = CreateCollectorCrate();
    var netIdHash = PowerPrefabNames.GetStableHashCode(PowerZdoVars.PowerSystem_NetworkId);
    ZDOExtraData.Set(crateNv.Zdo!.m_uid, netIdHash, "net_collector");

    var first = CreateGroundDrop("Wood", 6, new Vector3(2f, 0f, 0f), isOwner: false, addRigidbody: true, initialKinematic: false);
    var second = CreateGroundDrop("Stone", 8, new Vector3(3f, 0f, 0f), isOwner: false, addRigidbody: true, initialKinematic: false);
    var noRb = CreateGroundDrop("Resin", 3, new Vector3(4f, 0f, 0f), isOwner: true, addRigidbody: false);

    _overlapResults = new Collider?[] { first.col, second.col, noRb.col };

    InvokeLifecycle(vacuum, "Update");

    Assert.Multiple(() =>
    {
      Assert.That(first.nvState.ClaimOwnershipCalls, Is.EqualTo(1));
      Assert.That(first.rb!.isKinematic, Is.True);
      Assert.That(second.nvState.ClaimOwnershipCalls, Is.EqualTo(0));
      Assert.That(second.rb!.isKinematic, Is.False);
      Assert.That(noRb.nvState.ClaimOwnershipCalls, Is.EqualTo(0));
      Assert.That(SpawnBeamCalls, Has.Count.EqualTo(1));
      Assert.That(SpawnBeamCalls[0].CrateConnectionPos, Is.EqualTo(new Vector3(0f, 1.5f, 0f)));
      Assert.That(SpawnBeamCalls[0].ItemStartPos, Is.EqualTo(new Vector3(2f, 0f, 0f)));
      Assert.That(SpawnBeamCalls[0].ItemLabel, Is.EqualTo("+6 Wood"));
      Assert.That(SpawnBeamCalls[0].Duration, Is.EqualTo(0.5f).Within(1e-4f));
    });
    mockPower.Received(2).TryConsumeNetworkEnergy("net_collector", 5f);
  }

  [Test]
  public void Update_StepActivePulls_ArcsItemMidPullAndDestroysOnFullStackCompletion()
  {
    AttachVisualPoolInstance();
    var fakeScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, fakeScene);

    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    var drop = CreateGroundDrop("Iron", 10, new Vector3(4f, 0f, 0f), addRigidbody: false);
    _overlapResults = new Collider?[] { drop.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Has.Count.EqualTo(1));

    // Mid-pull (t = 0.5): arcs upward above straight lerp midpoint (2, 0.75, 0)
    _harness.Registry.TimeSeconds += 0.25f;
    _harness.Registry.DeltaTime = 0.25f;
    InvokeLifecycle(vacuum, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(drop.go.transform.position.x, Is.EqualTo(2f).Within(1e-3f));
      Assert.That(drop.go.transform.position.y, Is.GreaterThan(0.75f));
      Assert.That(invState.AddedItems, Is.Empty);
      Assert.That(DestroyedGameObjects, Is.Empty);
    });

    // Finish pull (t = 1.0): clones item, adds to inventory, destroys world drop
    _harness.Registry.TimeSeconds += 0.25f;
    _harness.Registry.DeltaTime = 0.25f;
    InvokeLifecycle(vacuum, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(invState.AddedItems, Has.Count.EqualTo(1));
      Assert.That(invState.AddedItems[0].m_stack, Is.EqualTo(10));
      Assert.That(invState.AddedItems[0], Is.Not.SameAs(drop.drop.m_itemData));
      Assert.That(DestroyedGameObjects, Is.EqualTo(new[] { drop.go }));
    });
  }

  [Test]
  public void Update_StepActivePulls_PartialStackRestoresKinematicAndCallsSetStack()
  {
    AttachVisualPoolInstance();
    var fakeScene = (ZNetScene)RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene));
    ZNetSceneInstanceField.SetValue(null, fakeScene);

    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    invState.Width = 1;
    invState.Height = 1;
    invState.Items.Add(new ItemDrop.ItemData
    {
      m_stack = 45,
      m_dropPrefab = new GameObject("Wood"),
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood", m_maxStackSize = 50 }
    });

    var drop = CreateGroundDrop("Wood", 12, new Vector3(3f, 0f, 0f), maxStack: 50, initialKinematic: false);
    _overlapResults = new Collider?[] { drop.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(drop.rb!.isKinematic, Is.True);

    _harness.Registry.TimeSeconds += 0.6f;
    _harness.Registry.DeltaTime = 0.6f;
    InvokeLifecycle(vacuum, "Update");

    Assert.Multiple(() =>
    {
      Assert.That(invState.AddedItems, Has.Count.EqualTo(1));
      Assert.That(invState.AddedItems[0].m_stack, Is.EqualTo(5));
      Assert.That(SetStackCalls[drop.drop], Is.EqualTo(7));
      Assert.That(drop.drop.m_itemData.m_stack, Is.EqualTo(7));
      Assert.That(drop.rb.isKinematic, Is.False);
      Assert.That(DestroyedGameObjects, Is.Empty);
    });
  }

  [Test]
  public void Update_StepActivePulls_RestoresKinematicWhenInventoryNullOrAddFails()
  {
    AttachVisualPoolInstance();
    var (_, vacuum1, _, _, container1, invState1) = CreateCollectorCrate();
    var drop1 = CreateGroundDrop("Wood", 5, new Vector3(2f, 0f, 0f), initialKinematic: false);
    _overlapResults = new Collider?[] { drop1.col };
    InvokeLifecycle(vacuum1, "Update");
    Assert.That(drop1.rb!.isKinematic, Is.True);

    // Inventory disappears before pull finishes
    container1.Inventory = null;
    _harness.Registry.TimeSeconds += 0.6f;
    _harness.Registry.DeltaTime = 0.6f;
    InvokeLifecycle(vacuum1, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(drop1.rb.isKinematic, Is.False);
      Assert.That(invState1.AddedItems, Is.Empty);
    });

    // Inventory.AddItem returns false
    var (_, vacuum2, _, _, _, invState2) = CreateCollectorCrate();
    var drop2 = CreateGroundDrop("Stone", 4, new Vector3(2f, 0f, 0f), initialKinematic: false);
    _overlapResults = new Collider?[] { drop2.col };
    _harness.Registry.TimeSeconds += 2f;
    InvokeLifecycle(vacuum2, "Update");
    invState2.AddItemResult = false;
    _harness.Registry.TimeSeconds += 0.6f;
    _harness.Registry.DeltaTime = 0.6f;
    InvokeLifecycle(vacuum2, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(drop2.rb!.isKinematic, Is.False);
      Assert.That(invState2.AddedItems, Is.Empty);
      Assert.That(DestroyedGameObjects, Is.Empty);
    });
  }

  [Test]
  public void Update_StepActivePulls_CancelsWhenDropStackZeroOrNetViewInvalid()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    var dropZero = CreateGroundDrop("Wood", 5, new Vector3(2f, 0f, 0f));
    var dropBadNv = CreateGroundDrop("Stone", 5, new Vector3(3f, 0f, 0f));
    _overlapResults = new Collider?[] { dropZero.col, dropBadNv.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Has.Count.EqualTo(2));

    dropZero.drop.m_itemData.m_stack = 0;
    dropBadNv.nvState.IsValid = false;

    _harness.Registry.TimeSeconds += 0.6f;
    _harness.Registry.DeltaTime = 0.6f;
    InvokeLifecycle(vacuum, "Update");

    Assert.Multiple(() =>
    {
      Assert.That(invState.AddedItems, Is.Empty);
      Assert.That(DestroyedGameObjects, Is.Empty);
    });
  }

  [Test]
  public void Update_BuildSlotSnapshot_HandlesNullEmptySharedNameAndCustomData()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    invState.Width = 2;
    invState.Height = 1;
    invState.Items.Add(null!);
    invState.Items.Add(new ItemDrop.ItemData { m_stack = 0 });
    invState.Items.Add(new ItemDrop.ItemData
    {
      m_stack = 10,
      m_quality = 1,
      m_variant = 0,
      m_dropPrefab = null,
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_wood", m_maxStackSize = 50 },
      m_customData = new Dictionary<string, string> { ["k"] = "v" }
    });
    invState.Items.Add(new ItemDrop.ItemData
    {
      m_stack = 48,
      m_quality = 1,
      m_variant = 0,
      m_dropPrefab = new GameObject("Stone"),
      m_shared = new ItemDrop.ItemData.SharedData { m_name = "$item_stone", m_maxStackSize = 50 }
    });

    // Only 2 slots total (both occupied), so Stone can only top up the remaining 2 units
    var stoneDrop = CreateGroundDrop("Stone", 10, new Vector3(2f, 0f, 0f), maxStack: 50);
    _overlapResults = new Collider?[] { stoneDrop.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(SpawnBeamCalls, Has.Count.EqualTo(1));
    Assert.That(SpawnBeamCalls[0].ItemLabel, Is.EqualTo("+2 Stone"));
  }

  [Test]
  public void OnDisable_RestoresOriginalKinematicFlagsAndClearsActivePulls()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, invState) = CreateCollectorCrate();
    var dynamicDrop = CreateGroundDrop("Wood", 5, new Vector3(2f, 0f, 0f), initialKinematic: false);
    var kinematicDrop = CreateGroundDrop("Stone", 5, new Vector3(3f, 0f, 0f), initialKinematic: true);
    var noRbDrop = CreateGroundDrop("Flint", 5, new Vector3(4f, 0f, 0f), addRigidbody: false);
    _overlapResults = new Collider?[] { dynamicDrop.col, kinematicDrop.col, noRbDrop.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.Multiple(() =>
    {
      Assert.That(dynamicDrop.rb!.isKinematic, Is.True);
      Assert.That(kinematicDrop.rb!.isKinematic, Is.True);
    });

    InvokeLifecycle(vacuum, "OnDisable");
    Assert.Multiple(() =>
    {
      Assert.That(dynamicDrop.rb!.isKinematic, Is.False);
      Assert.That(kinematicDrop.rb!.isKinematic, Is.True);
    });

    // Advancing time after OnDisable does not complete cleared pulls
    _harness.Registry.TimeSeconds += 0.8f;
    _harness.Registry.DeltaTime = 0.8f;
    _overlapResults = Array.Empty<Collider?>();
    InvokeLifecycle(vacuum, "Update");
    Assert.That(invState.AddedItems, Is.Empty);
  }

  [Test]
  public void Update_BatchesAndBroadcastsCollectorPullVisualsForStartedPulls()
  {
    AttachVisualPoolInstance();
    var (_, vacuum, _, _, _, _) = CreateCollectorCrate();

    // No items -> no broadcast
    _overlapResults = Array.Empty<Collider?>();
    InvokeLifecycle(vacuum, "Update");
    Assert.That(BroadcastPullBatches, Is.Empty);

    // Two items pulled in the same tick -> single batched broadcast with both events
    var wood = CreateGroundDrop("Wood", 6, new Vector3(2f, 0f, 0f), addRigidbody: false);
    var stone = CreateGroundDrop("Stone", 4, new Vector3(3f, 0f, 1f), addRigidbody: false);
    _harness.Registry.TimeSeconds += 2f;
    _overlapResults = new Collider?[] { wood.col, stone.col };

    InvokeLifecycle(vacuum, "Update");
    Assert.That(BroadcastPullBatches, Has.Count.EqualTo(1));
    Assert.That(BroadcastPullBatches[0], Has.Count.EqualTo(2));
    Assert.Multiple(() =>
    {
      Assert.That(BroadcastPullBatches[0][0].CrateConnectionPos, Is.EqualTo(new Vector3(0f, 1.5f, 0f)));
      Assert.That(BroadcastPullBatches[0][0].ItemStartPos, Is.EqualTo(new Vector3(2f, 0f, 0f)));
      Assert.That(BroadcastPullBatches[0][0].ItemPrefabName, Is.EqualTo("Wood"));
      Assert.That(BroadcastPullBatches[0][0].PullCount, Is.EqualTo(6));
      Assert.That(BroadcastPullBatches[0][0].Duration, Is.EqualTo(0.5f).Within(1e-4f));

      Assert.That(BroadcastPullBatches[0][1].CrateConnectionPos, Is.EqualTo(new Vector3(0f, 1.5f, 0f)));
      Assert.That(BroadcastPullBatches[0][1].ItemStartPos, Is.EqualTo(new Vector3(3f, 0f, 1f)));
      Assert.That(BroadcastPullBatches[0][1].ItemPrefabName, Is.EqualTo("Stone"));
      Assert.That(BroadcastPullBatches[0][1].PullCount, Is.EqualTo(4));
      Assert.That(BroadcastPullBatches[0][1].Duration, Is.EqualTo(0.5f).Within(1e-4f));
    });

    // Eitr shortage mid-tick broadcasts only the pulls that actually started
    BroadcastPullBatches.Clear();
    LogisticsConfig.RequireEitrPower.Value = true;
    LogisticsConfig.CollectorEitrCostPerStack.Value = 5f;
    LogisticsConfig.CollectorEitrCostPerMeter.Value = 0f;
    var mockPower = Substitute.For<IPowerService>();
    mockPower.IsPowerSystemActive.Returns(true);
    mockPower.TryConsumeNetworkEnergy("net_batch", 5f).Returns(true, false);
    PowerServiceRegistry.Register(mockPower);

    var (_, powerVacuum, _, crateNv, _, _) = CreateCollectorCrate();
    var netIdHash = PowerPrefabNames.GetStableHashCode(PowerZdoVars.PowerSystem_NetworkId);
    ZDOExtraData.Set(crateNv.Zdo!.m_uid, netIdHash, "net_batch");

    var first = CreateGroundDrop("Iron", 3, new Vector3(1.5f, 0f, 0f), addRigidbody: false);
    var second = CreateGroundDrop("Bronze", 5, new Vector3(2.5f, 0f, 0f), addRigidbody: false);
    _harness.Registry.TimeSeconds += 2f;
    _overlapResults = new Collider?[] { first.col, second.col };

    InvokeLifecycle(powerVacuum, "Update");
    Assert.That(BroadcastPullBatches, Has.Count.EqualTo(1));
    Assert.That(BroadcastPullBatches[0], Has.Count.EqualTo(1));
    Assert.That(BroadcastPullBatches[0][0].ItemPrefabName, Is.EqualTo("Iron"));
  }
}
