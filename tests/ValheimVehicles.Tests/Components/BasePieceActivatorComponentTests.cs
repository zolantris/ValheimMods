using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using NSubstitute;
using NUnit.Framework;
using NUnity;
using UnityEngine;
using ValheimVehicles.Components;
using ValheimVehicles.Controllers;
using ValheimVehicles.Enums;
using ValheimVehicles.Integrations;
using ValheimVehicles.Interfaces;
using ValheimVehicles.Shared.Constants;
using ValheimVehicles.SharedScripts;
using ValheimVehicles.Tests.RailSystem;
using ZdoWatcher;

namespace ValheimVehicles.Tests.Components;

[TestFixture]
[NonParallelizable]
public class BasePieceActivatorComponentTests
{
  private sealed class TestPieceActivator : BasePieceActivatorComponent
  {
    public IPieceActivatorHost? CustomHost { get; set; }
    public override IPieceActivatorHost Host => CustomHost!;

    public readonly List<string> CallOrder = new();
    public readonly List<ZNetView> SetParentCalls = new();
    public readonly List<(ZNetView NetView, bool IsNew)> AddPieceCalls = new();
    public Action<ZNetView>? OnAddPieceCallback;

    protected override void TrySetPieceToParent(ZNetView netView)
    {
      CallOrder.Add("TrySetPieceToParent");
      SetParentCalls.Add(netView);
    }

    protected override void AddPiece(ZNetView netView, bool isNewPiece = false)
    {
      CallOrder.Add("AddPiece");
      AddPieceCalls.Add((netView, isNewPiece));
      OnAddPieceCallback?.Invoke(netView);
    }

    public void EnqueueNewPendingPiece(ZNetView netView) => _newPendingPiecesQueue.Add(netView);
    public void CallFinalizeTransform(ZNetView netView) => FinalizeTransform(netView);
    public IEnumerator CallInitPersistentIdRoutine() => InitPersistentIdRoutine();
    public int NewPendingQueueCount => _newPendingPiecesQueue.Count;
  }

  private static readonly FieldInfo ZNetInstanceField =
    typeof(ZNet).GetField("m_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetSceneInstanceField =
    typeof(ZNetScene).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoManInstanceField =
    typeof(ZDOMan).GetField("s_instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZdoWatchInstanceField =
    typeof(ZdoWatchController).GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo ZNetViewZdoField =
    typeof(ZNetView).GetField("m_zdo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
  private static readonly FieldInfo SwivelHostField =
    typeof(SwivelPieceActivator).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic)!;

  private UnityTestHarness _unity = null!;
  private RigidbodyHarnessModule _rbModule = null!;
  private Harmony _harmony = null!;
  private readonly List<ZDO> _createdZdos = new();

  private ZNet? _prevZNet;
  private ZNetScene? _prevZNetScene;
  private ZDOMan? _prevZdoMan;
  private ZdoWatchController? _prevZdoWatch;
  private bool _prevForceDisableInit;
  private BepInEx.Configuration.ConfigFile _configFile = null!;
  private string _tempConfigPath = string.Empty;
  private BepInEx.Configuration.ConfigEntry<global::ValheimVehicles.Enums.VehiclePhysicsMode>? _prevPhysicsMode;

  private static bool _inLoadingScreen;
  private static bool _tryInitTempPieceResult;
  private static int _tryInitTempPieceCalls;
  private static int _resyncStrandedCalls;
  private static int _addInactiveCalls;
  private static int _startActivateInterceptCalls;
  private static bool _interceptStartActivate;
  private static int _swivelStartActivateCalls;
  private static bool _interceptActivatePiece;
  private static readonly List<(BasePieceActivatorComponent Activator, ZNetView NetView)> ActivatePieceCalls = new();
  private static readonly List<(VehiclePiecesController Controller, ZNetView NetView)> VehicleActivatePieceCalls = new();
  private static readonly Dictionary<int, GameObject?> ZdoGameObjects = new();
  private static readonly Dictionary<ZDO, int> VehicleParentIds = new();

  [SetUp]
  public void SetUp()
  {
    _unity = new UnityTestHarness();
    _rbModule = new RigidbodyHarnessModule();
    _unity.UseModule(_rbModule);
    _unity.UseModule(new UnityMathAndHierarchyModule());
    _harmony = new Harmony($"test.basepieceactivator.{Guid.NewGuid():N}");

    _prevZNet = (ZNet?)ZNetInstanceField.GetValue(null);
    _prevZNetScene = (ZNetScene?)ZNetSceneInstanceField.GetValue(null);
    _prevZdoMan = (ZDOMan?)ZdoManInstanceField.GetValue(null);
    _prevZdoWatch = (ZdoWatchController?)ZdoWatchInstanceField.GetValue(null);
    _prevForceDisableInit = ZNetView.m_forceDisableInit;
    ZNetView.m_forceDisableInit = true;
    _prevPhysicsMode = global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode;
    _tempConfigPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vv-bpa-{Guid.NewGuid():N}.cfg");
    _configFile = new BepInEx.Configuration.ConfigFile(_tempConfigPath, saveOnInit: false) { SaveOnConfigSet = false };
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode =
      _configFile.Bind("Propulsion", "DefaultPhysicsMode", global::ValheimVehicles.Enums.VehiclePhysicsMode.ForceSyncedRigidbody);

    ResetStaticState();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Register(global::SwivelMechanisms.Services.SwivelRuntimeBridge.Instance);

    SetHealthyGame(true);
    ZdoManInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZDOMan)));
    var fakeWatch = (ZdoWatchController)RuntimeHelpers.GetUninitializedObject(typeof(ZdoWatchController));
    ZdoWatchInstanceField.SetValue(null, fakeWatch);

    PatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), nameof(SwivelComponentBridge.Awake)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.Awake)), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(VehicleManager), "OnDisable"), nameof(SkipMethod));
    PatchPrefix(AccessTools.Method(typeof(WearNTear), "Awake"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnEnable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDisable"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(WearNTear), "OnDestroy"), nameof(SkipMethod));
    TryPatchPrefix(AccessTools.Method(typeof(ZNetView), "Awake"), nameof(SkipMethod));

    PatchPrefix(AccessTools.Method(typeof(ZNetScene), "InLoadingScreen"), nameof(InLoadingScreen_Prefix));
    PatchPrefix(AccessTools.Method(typeof(ZdoWatchController), nameof(ZdoWatchController.GetGameObject), new[] { typeof(int) }), nameof(GetGameObject_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.TryInitTempPiece), new[] { typeof(ZNetView) }), nameof(TryInitTempPiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.TryResyncStrandedLoadedPiece)), nameof(TryResyncStrandedLoadedPiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.AddInactivePiece)), nameof(AddInactivePiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.GetParentID), new[] { typeof(ZDO) }), nameof(GetParentId_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.StartActivatePendingPieces)), nameof(StartActivatePendingPieces_Prefix));
    PatchPrefix(AccessTools.Method(typeof(VehiclePiecesController), nameof(VehiclePiecesController.ActivatePiece), new[] { typeof(ZNetView) }), nameof(VehicleActivatePiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(BasePieceActivatorComponent), nameof(BasePieceActivatorComponent.StartActivatePendingPieces)), nameof(StartActivatePendingPieces_Prefix));
    PatchPrefix(AccessTools.Method(typeof(BasePieceActivatorComponent), nameof(BasePieceActivatorComponent.ActivatePiece), new[] { typeof(ZNetView) }), nameof(ActivatePiece_Prefix));
    PatchPrefix(AccessTools.Method(typeof(SwivelComponentBridge), nameof(SwivelComponentBridge.StartActivatePendingSwivelPieces)), nameof(SwivelStartActivate_Prefix));
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var zdo in _createdZdos)
    {
      try
      {
        ZDOExtraData.Release(zdo, zdo.m_uid);
      }
      catch
      {
        // Best-effort cleanup
      }
    }
    _createdZdos.Clear();

    ResetStaticState();
    global::ValheimVehicles.Interfaces.SwivelRuntimeBridgeRegistry.Reset();
    ZNetView.m_forceDisableInit = _prevForceDisableInit;
    global::ValheimVehicles.BepInExConfig.PropulsionConfig.DefaultPhysicsMode = _prevPhysicsMode!;
    try { if (System.IO.File.Exists(_tempConfigPath)) System.IO.File.Delete(_tempConfigPath); } catch { }
    ZNetInstanceField.SetValue(null, _prevZNet);
    ZNetSceneInstanceField.SetValue(null, _prevZNetScene);
    ZdoManInstanceField.SetValue(null, _prevZdoMan);
    ZdoWatchInstanceField.SetValue(null, _prevZdoWatch);

    _harmony.UnpatchAll(_harmony.Id);
    _unity.Dispose();
  }

  private void ResetStaticState()
  {
    BasePieceActivatorComponent.m_pendingPieces.Clear();
    BasePieceActivatorComponent.m_pendingTempPieces.Clear();
    VehiclePiecesController.ActiveInstances.Clear();
    SwivelComponentBridge.ActiveInstances.Clear();
    ZdoGameObjects.Clear();
    VehicleParentIds.Clear();
    ActivatePieceCalls.Clear();
    VehicleActivatePieceCalls.Clear();
    _inLoadingScreen = false;
    _tryInitTempPieceResult = false;
    _tryInitTempPieceCalls = 0;
    _resyncStrandedCalls = 0;
    _addInactiveCalls = 0;
    _startActivateInterceptCalls = 0;
    _interceptStartActivate = false;
    _swivelStartActivateCalls = 0;
    _interceptActivatePiece = false;
  }

  private void PatchPrefix(MethodBase? target, string prefixName)
  {
    Assert.That(target, Is.Not.Null, $"Target method for {prefixName} was not found.");
    _harmony.Patch(target!, prefix: new HarmonyMethod(typeof(BasePieceActivatorComponentTests), prefixName));
  }

  private void TryPatchPrefix(MethodBase? target, string prefixName)
  {
    if (target != null)
    {
      _harmony.Patch(target, prefix: new HarmonyMethod(typeof(BasePieceActivatorComponentTests), prefixName));
    }
  }

  private void SetHealthyGame(bool healthy)
  {
    if (healthy)
    {
      ZNetInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNet)));
      ZNetSceneInstanceField.SetValue(null, RuntimeHelpers.GetUninitializedObject(typeof(ZNetScene)));
    }
    else
    {
      ZNetInstanceField.SetValue(null, null);
      ZNetSceneInstanceField.SetValue(null, null);
    }
  }

  private ZDO CreateZdo(uint id, long ownerId = 1L)
  {
    var zdo = (ZDO)FormatterServices.GetUninitializedObject(typeof(ZDO));
    zdo.m_uid = new ZDOID(ownerId, id);
    if (ownerId != 0L)
    {
      zdo.SetOwner(ownerId);
    }
    _createdZdos.Add(zdo);
    return zdo;
  }

  private (GameObject Go, ZNetView Nv, ZDO Zdo) CreatePiece(string name, uint id = 1u, bool withZdo = true)
  {
    var go = new GameObject(name);
    var nv = go.AddComponent<ZNetView>();
    var zdo = withZdo ? CreateZdo(id) : null;
    ZNetViewZdoField.SetValue(nv, zdo);
    return (go, nv, zdo!);
  }

  private TestPieceActivator CreateActivator(string name = "Activator")
  {
    var go = new GameObject(name);
    var activator = go.AddComponent<TestPieceActivator>();
    activator.OnEnable();
    return activator;
  }

  private static bool SkipMethod() => false;

  private static bool InLoadingScreen_Prefix(ref bool __result)
  {
    __result = _inLoadingScreen;
    return false;
  }

  private static bool GetGameObject_Prefix(int id, ref GameObject? __result)
  {
    ZdoGameObjects.TryGetValue(id, out __result);
    return false;
  }

  private static bool TryInitTempPiece_Prefix(ref bool __result)
  {
    _tryInitTempPieceCalls++;
    __result = _tryInitTempPieceResult;
    return false;
  }

  private static bool TryResyncStrandedLoadedPiece_Prefix(ref bool __result)
  {
    _resyncStrandedCalls++;
    __result = false;
    return false;
  }

  private static bool AddInactivePiece_Prefix()
  {
    _addInactiveCalls++;
    return false;
  }

  private static bool GetParentId_Prefix(ZDO zdo, ref int __result)
  {
    VehicleParentIds.TryGetValue(zdo, out __result);
    return false;
  }

  private static bool StartActivatePendingPieces_Prefix()
  {
    if (!_interceptStartActivate) return true;
    _startActivateInterceptCalls++;
    return false;
  }

  private static bool ActivatePiece_Prefix(BasePieceActivatorComponent __instance, ZNetView netView)
  {
    if (!_interceptActivatePiece) return true;
    ActivatePieceCalls.Add((__instance, netView));
    return false;
  }

  private static bool VehicleActivatePiece_Prefix(VehiclePiecesController __instance, ZNetView netView)
  {
    if (!_interceptActivatePiece) return true;
    VehicleActivatePieceCalls.Add((__instance, netView));
    return false;
  }

  private static bool SwivelStartActivate_Prefix()
  {
    _swivelStartActivateCalls++;
    return false;
  }

  [Test]
  public void DefaultCallbacks_InvokeCleanly()
  {
    var activator = CreateActivator();
    Assert.DoesNotThrow(() => activator.OnActivationComplete(PendingPieceStateEnum.Complete));
    Assert.DoesNotThrow(() => activator.OnInitComplete());
  }

  [Test]
  public void InitPersistentIdRoutine_WaitsForHostNetViewAndNonZeroId()
  {
    var activator = CreateActivator();
    var initCalls = 0;
    activator.OnInitComplete = () => initCalls++;

    var (_, nv, _) = CreatePiece("HostPiece", 10u);
    var host = Substitute.For<IPieceActivatorHost>();
    var currentNv = (ZNetView?)null;
    var currentId = 0;
    host.GetNetView().Returns(_ => currentNv);
    host.GetPersistentId().Returns(_ => currentId);

    activator.StartInitPersistentId();
    _unity.StepUpdate();
    Assert.That(activator.IsInitialActivationComplete, Is.False);
    Assert.That(activator.CanActivatePendingPieces, Is.False);
    Assert.That(initCalls, Is.EqualTo(0));

    activator.CustomHost = host;
    _unity.StepUpdate();
    Assert.That(activator.IsInitialActivationComplete, Is.False);
    Assert.That(initCalls, Is.EqualTo(0));

    currentNv = nv;
    _unity.StepUpdate();
    Assert.That(activator.IsInitialActivationComplete, Is.False);
    Assert.That(activator.CanActivatePendingPieces, Is.False);

    currentId = 42;
    _unity.StepUpdate();
    Assert.That(activator.IsInitialActivationComplete, Is.True);
    Assert.That(activator.CanActivatePendingPieces, Is.True);
    Assert.That(initCalls, Is.EqualTo(1));

    // Verify CanActivatePendingPieces re-checks host and persistentId dynamically
    currentId = 0;
    Assert.That(activator.CanActivatePendingPieces, Is.False);
    currentId = 42;
    activator.CustomHost = null;
    Assert.That(activator.CanActivatePendingPieces, Is.False);
  }

  [Test]
  public void OnDisable_StopsRunningInitCoroutine()
  {
    var activator = CreateActivator();
    var initCalls = 0;
    activator.OnInitComplete = () => initCalls++;

    activator.StartInitPersistentId();
    activator.OnDisable();

    var (_, nv, _) = CreatePiece("HostPiece", 11u);
    var host = Substitute.For<IPieceActivatorHost>();
    host.GetNetView().Returns(nv);
    host.GetPersistentId().Returns(99);
    activator.CustomHost = host;

    _unity.StepUpdate();
    _unity.StepUpdate();

    Assert.That(activator.IsInitialActivationComplete, Is.False);
    Assert.That(initCalls, Is.EqualTo(0));
  }

  [Test]
  public void StartActivatePendingPieces_RespectsGuardsAndHandlesEmptyList()
  {
    var activator = CreateActivator();
    var states = new List<PendingPieceStateEnum>();
    activator.OnActivationComplete = s => states.Add(s);

    var (_, hostNv, _) = CreatePiece("Host", 20u);
    var host = Substitute.For<IPieceActivatorHost>();
    host.GetNetView().Returns(hostNv);
    host.GetPersistentId().Returns(500);
    activator.CustomHost = host;

    // Not init complete
    activator.StartActivatePendingPieces();
    Assert.That(states, Is.Empty);

    activator.StartInitPersistentId();
    _unity.StepUpdate();
    Assert.That(activator.CanActivatePendingPieces, Is.True);

    // Missing ZNet / ZNetScene
    SetHealthyGame(false);
    activator.StartActivatePendingPieces();
    Assert.That(states, Is.Empty);
    SetHealthyGame(true);

    // Inactive GameObject
    activator.gameObject.SetActive(false);
    activator.StartActivatePendingPieces();
    Assert.That(states, Is.Empty);
    activator.gameObject.SetActive(true);
    activator.OnEnable();

    // Missing pending list calls OnActivationComplete with current state
    activator.pieceState = PendingPieceStateEnum.Idle;
    activator.StartActivatePendingPieces();
    Assert.That(states, Is.EqualTo(new[] { PendingPieceStateEnum.Idle }));

    // Empty pending list also calls OnActivationComplete
    BasePieceActivatorComponent.m_pendingPieces[500] = new List<ZNetView>();
    activator.StartActivatePendingPieces();
    Assert.That(states.Count, Is.EqualTo(2));

    // Non-empty pending list starts coroutine and avoids duplicate start while running
    var (_, piece1, _) = CreatePiece("P1", 21u);
    BasePieceActivatorComponent.m_pendingPieces[500] = new List<ZNetView> { piece1 };
    _inLoadingScreen = true;
    activator.StartActivatePendingPieces();
    Assert.That(activator.IsPendingPieceActivationRunning, Is.True);

    // Calling again while already running does not restart
    activator.StartActivatePendingPieces();
    Assert.That(activator.IsPendingPieceActivationRunning, Is.True);

    _inLoadingScreen = false;
    _unity.StepFixedUpdate();
    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.Complete));
    Assert.That(activator.AddPieceCalls.Count, Is.EqualTo(1));
  }

  [Test]
  public void ActivatePendingPiecesCoroutine_HandlesZeroIdNullAndEmptyLists()
  {
    var activator = CreateActivator();
    var states = new List<PendingPieceStateEnum>();
    activator.OnActivationComplete = s => states.Add(s);

    var host = Substitute.For<IPieceActivatorHost>();
    host.GetPersistentId().Returns(0);
    activator.CustomHost = host;

    var zeroId = activator.ActivatePendingPiecesCoroutine();
    Assert.That(zeroId.MoveNext(), Is.False);
    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.Running));
    Assert.That(states, Is.EqualTo(new[] { PendingPieceStateEnum.Running }));

    host.GetPersistentId().Returns(777);
    var missing = activator.ActivatePendingPiecesCoroutine();
    Assert.That(missing.MoveNext(), Is.False);
    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.Complete));
    Assert.That(states[^1], Is.EqualTo(PendingPieceStateEnum.Complete));

    BasePieceActivatorComponent.m_pendingPieces[777] = new List<ZNetView>();
    var empty = activator.ActivatePendingPiecesCoroutine();
    Assert.That(empty.MoveNext(), Is.False);
    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.Complete));
  }

  [Test]
  public void ActivatePendingPiecesCoroutine_WaitsOnLoadingScreenAndForceResetsOnNullNetView()
  {
    var activator = CreateActivator();
    var states = new List<PendingPieceStateEnum>();
    activator.OnActivationComplete = s => states.Add(s);

    var host = Substitute.For<IPieceActivatorHost>();
    host.GetPersistentId().Returns(888);
    host.GetNetView().Returns((ZNetView?)null);
    activator.CustomHost = host;

    var (_, piece1, _) = CreatePiece("P1", 31u);
    BasePieceActivatorComponent.m_pendingPieces[888] = new List<ZNetView> { piece1 };

    _inLoadingScreen = true;
    var routine = activator.ActivatePendingPiecesCoroutine();
    Assert.That(routine.MoveNext(), Is.True);
    Assert.That(routine.Current, Is.TypeOf<WaitForFixedUpdate>());

    _inLoadingScreen = false;
    Assert.That(routine.MoveNext(), Is.False);
    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.ForceReset));
    Assert.That(states, Is.EqualTo(new[] { PendingPieceStateEnum.ForceReset }));
    Assert.That(activator.AddPieceCalls, Is.Empty);
  }

  [Test]
  public void ActivatePendingPiecesCoroutine_DrainsNewPendingPiecesQueueAcrossPasses()
  {
    var activator = CreateActivator();
    var states = new List<PendingPieceStateEnum>();
    activator.OnActivationComplete = s => states.Add(s);

    var (_, hostNv, _) = CreatePiece("Host", 40u);
    var host = Substitute.For<IPieceActivatorHost>();
    host.GetPersistentId().Returns(999);
    host.GetNetView().Returns(hostNv);
    activator.CustomHost = host;

    var (_, p1, _) = CreatePiece("P1", 41u);
    var (_, p2, _) = CreatePiece("P2", 42u);
    var (_, p3, _) = CreatePiece("P3", 43u);

    activator.OnAddPieceCallback = nv =>
    {
      if (nv == p1)
      {
        activator.EnqueueNewPendingPiece(p3);
      }
    };

    BasePieceActivatorComponent.m_pendingPieces[999] = new List<ZNetView> { p1, p2 };

    var routine = activator.ActivatePendingPiecesCoroutine();
    while (routine.MoveNext()) { }

    Assert.That(activator.pieceState, Is.EqualTo(PendingPieceStateEnum.Complete));
    Assert.That(states, Is.EqualTo(new[] { PendingPieceStateEnum.Complete }));
    Assert.That(activator.AddPieceCalls.Count, Is.EqualTo(3));
    Assert.That(BasePieceActivatorComponent.m_pendingPieces[999], Is.Empty);
    Assert.That(activator.NewPendingQueueCount, Is.EqualTo(0));
  }

  [Test]
  public void FinalizeTransform_AndActivatePiece_ApplyZdoTransformAndEnableWearNTear()
  {
    var activator = CreateActivator();
    Assert.DoesNotThrow(() => activator.CallFinalizeTransform(null!));

    var (_, nvNoZdo, _) = CreatePiece("NoZdo", withZdo: false);
    Assert.DoesNotThrow(() => activator.CallFinalizeTransform(nvNoZdo));

    var (go, nv, zdo) = CreatePiece("PieceWithWnt", 50u);
    var expectedPos = new Vector3(1f, 2f, 3f);
    var expectedRot = new Vector3(0f, 90f, 0f);
    zdo.Set(VehicleZdoVars.MBPositionHash, expectedPos);
    zdo.Set(VehicleZdoVars.MBRotationVecHash, expectedRot);
    var wnt = go.AddComponent<WearNTear>();
    wnt.enabled = false;

    activator.ActivatePiece(nv);

    Assert.That(activator.CallOrder, Is.EqualTo(new[] { "TrySetPieceToParent", "AddPiece" }));
    Assert.That(go.transform.localPosition.x, Is.EqualTo(expectedPos.x).Within(1e-4f));
    Assert.That(go.transform.localPosition.y, Is.EqualTo(expectedPos.y).Within(1e-4f));
    Assert.That(go.transform.localPosition.z, Is.EqualTo(expectedPos.z).Within(1e-4f));
    Assert.That(Quaternion.Angle(go.transform.localRotation, Quaternion.Euler(expectedRot)), Is.LessThan(0.1f));
    Assert.That(wnt.enabled, Is.True);
  }

  [Test]
  public void GetSwivelParentId_ReturnsConfiguredInt()
  {
    var zdo = CreateZdo(60u);
    Assert.That(BasePieceActivatorComponent.GetSwivelParentId(zdo), Is.EqualTo(0));

    zdo.Set(VehicleZdoVars.SwivelParentId, 12345);
    Assert.That(BasePieceActivatorComponent.GetSwivelParentId(zdo), Is.EqualTo(12345));
  }

  [Test]
  public void AddPendingPiece_GuardsAndDeduplicatesAndTriggersSubsequentActivations()
  {
    var (_, p1, _) = CreatePiece("P1", 70u);
    var (_, p2, _) = CreatePiece("P2", 71u);
    var (_, noZdo, _) = CreatePiece("NoZdo", withZdo: false);

    SetHealthyGame(false);
    BasePieceActivatorComponent.AddPendingPiece(300, p1);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces.ContainsKey(300), Is.False);
    SetHealthyGame(true);

    BasePieceActivatorComponent.AddPendingPiece(300, null!);
    BasePieceActivatorComponent.AddPendingPiece(300, noZdo);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces.ContainsKey(300), Is.False);

    var vehicleController = new GameObject("VehPieces").AddComponent<VehiclePiecesController>();
    VehiclePiecesController.ActiveInstances[300] = vehicleController;
    var swivelBridge = new GameObject("Swivel").AddComponent<SwivelComponentBridge>();
    SwivelComponentBridge.ActiveInstances[300] = swivelBridge;

    _interceptStartActivate = true;

    // First piece creates list (note: production early-returns without checking activation flags on first piece)
    BasePieceActivatorComponent.AddPendingPiece(300, p1, skipActivation: false, isVehicle: true, isSwivel: true);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces[300], Is.EqualTo(new[] { p1 }));

    // Duplicate does not add twice, still triggers activation when flags allow
    BasePieceActivatorComponent.AddPendingPiece(300, p1, skipActivation: false, isVehicle: true, isSwivel: true);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces[300].Count, Is.EqualTo(1));
    Assert.That(_startActivateInterceptCalls, Is.EqualTo(1));
    Assert.That(_swivelStartActivateCalls, Is.EqualTo(1));

    // Distinct second piece with skipActivation=true does not trigger activation
    BasePieceActivatorComponent.AddPendingPiece(300, p2, skipActivation: true, isVehicle: true, isSwivel: true);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces[300].Count, Is.EqualTo(2));
    Assert.That(_startActivateInterceptCalls, Is.EqualTo(1));
    Assert.That(_swivelStartActivateCalls, Is.EqualTo(1));
  }

  [Test]
  public void IsExcludedPrefab_IdentifiesVehiclesAndContainer()
  {
    Assert.That(BasePieceActivatorComponent.IsExcludedPrefab(new GameObject(PrefabNames.WaterVehicleShip + "(Clone)")), Is.True);
    Assert.That(BasePieceActivatorComponent.IsExcludedPrefab(new GameObject(PrefabNames.LandVehicle + "(Clone)")), Is.True);
    Assert.That(BasePieceActivatorComponent.IsExcludedPrefab(new GameObject(PrefabNames.VehiclePiecesContainer + "(Clone)")), Is.True);
    Assert.That(BasePieceActivatorComponent.IsExcludedPrefab(new GameObject("wood_floor")), Is.False);
  }

  [Test]
  public void InitPiece_CoversAllGuardsAndParentRoutingPaths()
  {
    _interceptActivatePiece = true;
    var (_, woodNv, woodZdo) = CreatePiece("wood_floor", 80u);

    // Unhealthy game
    SetHealthyGame(false);
    BasePieceActivatorComponent.InitPiece(woodNv);
    Assert.That(_tryInitTempPieceCalls, Is.EqualTo(0));
    SetHealthyGame(true);

    // Null netView
    BasePieceActivatorComponent.InitPiece(null!);
    Assert.That(_tryInitTempPieceCalls, Is.EqualTo(0));

    // Temp piece handled
    _tryInitTempPieceResult = true;
    BasePieceActivatorComponent.InitPiece(woodNv);
    Assert.That(_tryInitTempPieceCalls, Is.EqualTo(1));
    _tryInitTempPieceResult = false;

    // Excluded prefab
    var (_, excludedNv, _) = CreatePiece(PrefabNames.WaterVehicleShip + "(Clone)", 81u);
    BasePieceActivatorComponent.InitPiece(excludedNv);
    Assert.That(ActivatePieceCalls, Is.Empty);

    // Non-kinematic non-ram Rigidbody returns early
    var (dynGo, dynNv, dynZdo) = CreatePiece("dynamic_crate", 82u);
    var dynRb = dynGo.AddComponent<Rigidbody>();
    dynRb.isKinematic = false;
    dynZdo.Set(VehicleZdoVars.SwivelParentId, 111);
    BasePieceActivatorComponent.InitPiece(dynNv);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces.ContainsKey(111), Is.False);

    // Non-kinematic RAM prefab is allowed through
    var (ramGo, ramNv, ramZdo) = CreatePiece(PrefabNames.RamBladePrefix + "_iron", 83u);
    var ramRb = ramGo.AddComponent<Rigidbody>();
    ramRb.isKinematic = false;
    ramZdo.Set(VehicleZdoVars.SwivelParentId, 112);
    BasePieceActivatorComponent.InitPiece(ramNv);
    Assert.That(BasePieceActivatorComponent.m_pendingPieces.ContainsKey(112), Is.True);

    // Null ZDO returns early
    var (_, noZdoNv, _) = CreatePiece("no_zdo_piece", withZdo: false);
    BasePieceActivatorComponent.InitPiece(noZdoNv);
    Assert.That(ActivatePieceCalls, Is.Empty);

    // Loaded swivel parent activates directly
    var swivelParentGo = new GameObject("SwivelParent");
    var swivelActivator = swivelParentGo.AddComponent<SwivelPieceActivator>();
    SwivelHostField.SetValue(swivelActivator, new GameObject("SwivelHost").AddComponent<SwivelComponentBridge>());
    ZdoGameObjects[200] = swivelParentGo;
    woodZdo.Set(VehicleZdoVars.SwivelParentId, 200);
    BasePieceActivatorComponent.InitPiece(woodNv);
    Assert.That(ActivatePieceCalls.Count, Is.EqualTo(1));
    Assert.That(ActivatePieceCalls[0].Activator, Is.SameAs(swivelActivator));

    // Unloaded swivel parent queues pending piece and falls through to vehicle parent check
    var (_, vPieceNv, vPieceZdo) = CreatePiece("v_piece", 84u);
    var vehicleGo = new GameObject("VehicleParent");
    var manager = vehicleGo.AddComponent<VehicleManager>();
    var piecesController = new GameObject("PiecesController").AddComponent<VehiclePiecesController>();
    manager.PiecesController = piecesController;
    ZdoGameObjects[300] = vehicleGo;
    VehicleParentIds[vPieceZdo] = 300;
    BasePieceActivatorComponent.InitPiece(vPieceNv);
    Assert.That(ActivatePieceCalls.Count, Is.EqualTo(1));
    Assert.That(VehicleActivatePieceCalls.Count, Is.EqualTo(1));
    Assert.That(VehicleActivatePieceCalls[0].Controller, Is.SameAs(piecesController));
    Assert.That(VehicleActivatePieceCalls[0].NetView, Is.SameAs(vPieceNv));

    // Unloaded vehicle parent resyncs and adds inactive piece
    var (_, strandedNv, strandedZdo) = CreatePiece("stranded_piece", 85u);
    VehicleParentIds[strandedZdo] = 404;
    BasePieceActivatorComponent.InitPiece(strandedNv);
    Assert.That(_resyncStrandedCalls, Is.EqualTo(1));
    Assert.That(_addInactiveCalls, Is.EqualTo(1));

    // Vehicle parent with null PiecesController also resyncs and adds inactive piece
    var vehicleNoPiecesGo = new GameObject("VehicleNoPieces");
    vehicleNoPiecesGo.AddComponent<VehicleManager>();
    ZdoGameObjects[405] = vehicleNoPiecesGo;
    var (_, nullPcNv, nullPcZdo) = CreatePiece("null_pc_piece", 86u);
    VehicleParentIds[nullPcZdo] = 405;
    BasePieceActivatorComponent.InitPiece(nullPcNv);
    Assert.That(_resyncStrandedCalls, Is.EqualTo(2));
    Assert.That(_addInactiveCalls, Is.EqualTo(2));
  }
}
